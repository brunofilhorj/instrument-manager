using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Papéis, instrumentos e aliases, com a quarentena, as referências pendentes e a outbox do conflito de identidade.
/// </summary>
public static class IdentityMigrationV001
{
    public const int Version = 1;

    public const string Name = "identity";

    public static string Up { get; } = Build();

    private static string Build()
    {
        var all = SqlList(Enum.GetValues<IdentifierType>());
        var global = SqlList(IdentifierTypes.WithScope(IdentifierScope.Global));
        var source = SqlList(IdentifierTypes.WithScope(IdentifierScope.Source));
        var kinds = SqlList(Enum.GetValues<InstrumentKind>());
        var statuses = SqlList(Enum.GetValues<InstrumentStatus>());

        return $"""
            CREATE TABLE security (
                security_id uuid PRIMARY KEY,
                isin text NULL,
                share_class text NULL,
                issuer_id uuid NOT NULL,
                CONSTRAINT ck_security_isin_present CHECK (isin IS NULL OR length(btrim(isin)) > 0)
            );

            -- Um papel por ISIN. ENBR3 e ENBR3F compartilham esta linha.
            CREATE UNIQUE INDEX ux_security_isin
                ON security (isin)
                WHERE isin IS NOT NULL;

            CREATE TABLE instrument (
                instrument_id uuid PRIMARY KEY,
                kind text NOT NULL,
                subtype text NULL,
                segment text NULL,
                -- À vista, fracionário etc. Separa linhas que dividem o ISIN.
                market text NULL,
                status text NOT NULL,
                name text NOT NULL,
                currency text NOT NULL,
                security_id uuid NULL REFERENCES security (security_id),
                issuer_id uuid NULL,
                asset_id uuid NULL,
                underlying_ref uuid NULL,
                CONSTRAINT ck_instrument_kind CHECK (kind IN ({kinds})),
                CONSTRAINT ck_instrument_status CHECK (status IN ({statuses})),
                CONSTRAINT ck_instrument_name CHECK (length(btrim(name)) > 0),
                CONSTRAINT ck_instrument_currency CHECK (length(btrim(currency)) > 0)
            );

            CREATE INDEX ix_instrument_security
                ON instrument (security_id);

            CREATE TABLE instrument_aliases (
                alias_id uuid PRIMARY KEY,
                instrument_id uuid NOT NULL REFERENCES instrument (instrument_id),
                id_type text NOT NULL,
                id_value text NOT NULL,
                source_system text NOT NULL,
                valid_from date NULL,
                valid_to date NULL,
                CONSTRAINT ck_instrument_aliases_id_type CHECK (id_type IN ({all})),
                CONSTRAINT ck_instrument_aliases_id_value CHECK (length(btrim(id_value)) > 0),
                CONSTRAINT ck_instrument_aliases_source CHECK (length(btrim(source_system)) > 0),
                CONSTRAINT ck_instrument_aliases_period CHECK (
                    valid_to IS NULL OR valid_from IS NULL OR valid_to >= valid_from)
            );

            -- Tipos globais vigentes. ISIN fica de fora: o mesmo papel cabe em mais de uma linha.
            CREATE UNIQUE INDEX {IdentitySchema.GlobalActiveIndex}
                ON instrument_aliases (id_type, id_value)
                WHERE valid_to IS NULL AND id_type IN ({global});

            -- Tipos de fornecedor: o mesmo código pode existir em fontes diferentes.
            CREATE UNIQUE INDEX {IdentitySchema.SourceActiveIndex}
                ON instrument_aliases (id_type, source_system, id_value)
                WHERE valid_to IS NULL AND id_type IN ({source});

            -- Cobre o ISIN, que não entra no índice único, e o histórico com valid_to preenchido.
            CREATE INDEX ix_instrument_aliases_type_value
                ON instrument_aliases (id_type, id_value);

            -- A linha que alimenta o cadastro, por fonte. As outras linhas do instrumento só contribuem com aliases.
            CREATE TABLE instrument_current_line (
                instrument_id uuid NOT NULL REFERENCES instrument (instrument_id),
                source_system text NOT NULL,
                line_id text NOT NULL,
                reported_on date NULL,
                trading_start date NULL,
                PRIMARY KEY (instrument_id, source_system),
                CONSTRAINT ck_instrument_current_line_source CHECK (length(btrim(source_system)) > 0),
                CONSTRAINT ck_instrument_current_line_id CHECK (length(btrim(line_id)) > 0)
            );

            -- Guarda os identificadores do conflito para a decisão reatribuir o alias.
            CREATE TABLE quarantine (
                quarantine_id uuid PRIMARY KEY,
                source_system text NOT NULL,
                reason text NOT NULL,
                instrument_ids uuid[] NOT NULL,
                identifiers jsonb NOT NULL DEFAULT '[]'::jsonb,
                recorded_at timestamptz NOT NULL,
                resolved_at timestamptz NULL,
                issue_id text NULL,
                decision text NULL,
                target_instrument_id uuid NULL,
                CONSTRAINT ck_quarantine_source CHECK (length(btrim(source_system)) > 0),
                CONSTRAINT ck_quarantine_reason CHECK (length(btrim(reason)) > 0),
                CONSTRAINT ck_quarantine_identifiers CHECK (jsonb_typeof(identifiers) = 'array'),
                CONSTRAINT ck_quarantine_issue_id CHECK (issue_id IS NULL OR length(btrim(issue_id)) > 0),
                CONSTRAINT ck_quarantine_decision CHECK (decision IS NULL OR length(btrim(decision)) > 0)
            );

            CREATE INDEX ix_quarantine_open
                ON quarantine (recorded_at)
                WHERE resolved_at IS NULL;

            -- Item à espera do instrumento que cita, um por chave. payload é o que se tenta de novo.
            -- Alias novo igual a uma das alias_keys soma em marks; a linha volta a ser tentada enquanto marks > checked_marks.
            CREATE TABLE pending_references (
                pending_id uuid PRIMARY KEY,
                source_system text NOT NULL,
                item_type text NOT NULL,
                item_key text NOT NULL,
                kind text NULL,
                identifiers jsonb NOT NULL,
                alias_keys text[] NOT NULL,
                payload jsonb NOT NULL,
                required boolean NOT NULL,
                observed_at timestamptz NOT NULL,
                recorded_at timestamptz NOT NULL,
                expires_at timestamptz NOT NULL,
                expired_at timestamptz NULL,
                marks bigint NOT NULL DEFAULT 0,
                checked_marks bigint NOT NULL DEFAULT 0,
                trace_parent text NULL,
                CONSTRAINT uq_pending_item UNIQUE (source_system, item_type, item_key),
                CONSTRAINT ck_pending_source CHECK (length(btrim(source_system)) > 0),
                CONSTRAINT ck_pending_item_type CHECK (length(btrim(item_type)) > 0),
                CONSTRAINT ck_pending_item_key CHECK (length(btrim(item_key)) > 0),
                CONSTRAINT ck_pending_identifiers CHECK (jsonb_typeof(identifiers) = 'array'),
                CONSTRAINT ck_pending_payload CHECK (jsonb_typeof(payload) = 'object')
            );

            CREATE INDEX ix_pending_alias_keys ON pending_references USING gin (alias_keys);

            -- Outbox do conflito de identidade. O prefixo existe porque o Normalizer e o Master usam o mesmo banco.
            -- trace_parent é o traceparent W3C do span que gravou a linha; sem tracing, nulo.
            CREATE TABLE normalizer_outbox (
                event_id text PRIMARY KEY,
                type text NOT NULL,
                schema_version integer NOT NULL,
                subject text NOT NULL,
                occurred_at timestamptz NOT NULL,
                correlation_id text NULL,
                causation_id text NULL,
                payload jsonb NOT NULL,
                trace_parent text NULL,
                published_at timestamptz NULL,
                CONSTRAINT ck_normalizer_outbox_event_id CHECK (length(btrim(event_id)) > 0),
                CONSTRAINT ck_normalizer_outbox_type CHECK (length(btrim(type)) > 0),
                CONSTRAINT ck_normalizer_outbox_schema_version CHECK (schema_version > 0),
                CONSTRAINT ck_normalizer_outbox_subject CHECK (length(btrim(subject)) > 0),
                CONSTRAINT ck_normalizer_outbox_payload CHECK (jsonb_typeof(payload) = 'object')
            );

            CREATE INDEX ix_normalizer_outbox_unpublished
                ON normalizer_outbox (occurred_at)
                WHERE published_at IS NULL;

            -- Tabela própria: o Master já usa applied_dq_resolved no mesmo banco.
            CREATE TABLE normalizer_applied_dq_resolved (
                event_id text PRIMARY KEY,
                applied_at timestamptz NOT NULL,
                CONSTRAINT ck_normalizer_applied_dq_resolved_event CHECK (length(btrim(event_id)) > 0)
            );
            """;
    }

    private static string SqlList<T>(IEnumerable<T> values) where T : struct, Enum =>
        string.Join(", ", values.Select(value => $"'{value}'"));
}
