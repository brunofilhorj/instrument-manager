namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Schema do Master: claims imutáveis, histórico resolvido, outbox, modelo de leitura, recálculo por política e
/// divergência Shadow.
/// <c>instrument</c> e <c>security</c> já nascem na migração de identidade e são as linhas de escrita.
/// </summary>
public static class MasterMigrationV001
{
    public const int Version = 1;

    public const string Name = "master";

    public static string Up { get; } =
        """
        CREATE TABLE claim (
            claim_id uuid PRIMARY KEY,
            instrument_id uuid NOT NULL REFERENCES instrument (instrument_id),
            path text NOT NULL,
            value jsonb NOT NULL,
            source_id text NOT NULL,
            observed_at timestamptz NOT NULL,
            recorded_at timestamptz NOT NULL,
            confidence double precision NOT NULL,
            valid_from date NULL,
            valid_to date NULL,
            revoked boolean NOT NULL DEFAULT false,
            upstream_origin text NULL,
            -- Lote do Landing que trouxe o claim: liga o payload bruto ao claim e ao evento.
            batch_id text NULL,
            mode text NOT NULL DEFAULT 'Active',
            CONSTRAINT ck_claim_path CHECK (length(btrim(path)) > 0),
            CONSTRAINT ck_claim_source CHECK (length(btrim(source_id)) > 0),
            CONSTRAINT ck_claim_period CHECK (
                valid_to IS NULL OR valid_from IS NULL OR valid_to >= valid_from),
            CONSTRAINT ck_claim_upstream CHECK (
                upstream_origin IS NULL OR length(btrim(upstream_origin)) > 0),
            CONSTRAINT ck_claim_batch_id CHECK (batch_id IS NULL OR length(btrim(batch_id)) > 0),
            CONSTRAINT ck_claim_mode CHECK (mode IN ('Active', 'Shadow'))
        );

        CREATE INDEX ix_claim_instrument_path
            ON claim (instrument_id, path);

        -- Uma observação da mesma fonte não entra duas vezes. Reprocessar o candidato reutiliza o claim.
        CREATE UNIQUE INDEX ux_claim_observation_open
            ON claim (instrument_id, path, source_id, observed_at, value)
            WHERE valid_from IS NULL;

        CREATE UNIQUE INDEX ux_claim_observation_dated
            ON claim (instrument_id, path, source_id, observed_at, valid_from, value)
            WHERE valid_from IS NOT NULL;

        -- Claim nunca é sobrescrito. Correção entra como linha nova.
        CREATE FUNCTION reject_claim_mutation()
        RETURNS trigger
        LANGUAGE plpgsql
        AS $$
        BEGIN
            RAISE EXCEPTION 'claim is append-only';
        END;
        $$;

        CREATE TRIGGER trg_claim_append_only
            BEFORE UPDATE OR DELETE ON claim
            FOR EACH ROW
            EXECUTE FUNCTION reject_claim_mutation();

        CREATE TABLE resolved_field (
            instrument_id uuid NOT NULL REFERENCES instrument (instrument_id),
            path text NOT NULL,
            value jsonb NOT NULL,
            winning_claim_id uuid NOT NULL REFERENCES claim (claim_id),
            valid_from date NOT NULL,
            valid_to date NULL,
            recorded_at timestamptz NOT NULL,
            PRIMARY KEY (instrument_id, path, valid_from, recorded_at),
            CONSTRAINT ck_resolved_field_path CHECK (length(btrim(path)) > 0),
            CONSTRAINT ck_resolved_field_period CHECK (valid_to IS NULL OR valid_to >= valid_from)
        );

        -- Um valor vigente por caminho. O histórico fechado permanece nas linhas com valid_to.
        CREATE UNIQUE INDEX ux_resolved_field_open
            ON resolved_field (instrument_id, path)
            WHERE valid_to IS NULL;

        CREATE TABLE outbox (
            event_id text PRIMARY KEY,
            type text NOT NULL,
            schema_version integer NOT NULL,
            subject text NOT NULL,
            occurred_at timestamptz NOT NULL,
            correlation_id text NULL,
            causation_id text NULL,
            payload jsonb NOT NULL,
            -- traceparent W3C do span que gravou a linha; o dispatcher publica num span filho. Sem tracing, nulo.
            trace_parent text NULL,
            published_at timestamptz NULL,
            CONSTRAINT ck_outbox_event_id CHECK (length(btrim(event_id)) > 0),
            CONSTRAINT ck_outbox_type CHECK (length(btrim(type)) > 0),
            CONSTRAINT ck_outbox_schema_version CHECK (schema_version > 0),
            CONSTRAINT ck_outbox_subject CHECK (length(btrim(subject)) > 0),
            CONSTRAINT ck_outbox_payload CHECK (jsonb_typeof(payload) = 'object')
        );

        CREATE INDEX ix_outbox_unpublished
            ON outbox (occurred_at)
            WHERE published_at IS NULL;

        -- Modelo de leitura da Query API: projeção gravada na mesma transação do outbox. Não tem chave estrangeira
        -- para o modelo de escrita, porque a Query lê só estas tabelas.
        CREATE TABLE instrument_read (
            instrument_id uuid PRIMARY KEY,
            kind text NOT NULL,
            status text NOT NULL,
            version bigint NOT NULL,
            held_paths text[] NOT NULL,
            projected_at timestamptz NOT NULL,
            -- Resumo vigente para listar e filtrar sem ler instrument_read_field.
            issuer_cnpj text NULL,
            issuer_name text NULL,
            indexer text NULL,
            maturity_date date NULL,
            CONSTRAINT ck_instrument_read_version CHECK (version >= 0)
        );

        -- instrument_id no fim: a listagem pagina por ele.
        CREATE INDEX ix_instrument_read_kind
            ON instrument_read (kind, instrument_id);

        CREATE INDEX ix_instrument_read_issuer
            ON instrument_read (issuer_cnpj, instrument_id);

        CREATE INDEX ix_instrument_read_maturity
            ON instrument_read (maturity_date);

        -- Cópia do histórico bitemporal de resolved_field, para consultas com asOf.
        CREATE TABLE instrument_read_field (
            instrument_id uuid NOT NULL REFERENCES instrument_read (instrument_id) ON DELETE CASCADE,
            path text NOT NULL,
            value jsonb NOT NULL,
            valid_from date NOT NULL,
            valid_to date NULL,
            recorded_at timestamptz NOT NULL,
            PRIMARY KEY (instrument_id, path, valid_from, recorded_at)
        );

        CREATE TABLE instrument_read_alias (
            alias_id uuid PRIMARY KEY,
            instrument_id uuid NOT NULL REFERENCES instrument_read (instrument_id) ON DELETE CASCADE,
            id_type text NOT NULL,
            id_value text NOT NULL,
            source_system text NOT NULL,
            valid_from date NULL,
            valid_to date NULL
        );

        CREATE INDEX ix_instrument_read_alias_lookup
            ON instrument_read_alias (id_type, id_value);

        CREATE INDEX ix_instrument_read_alias_instrument
            ON instrument_read_alias (instrument_id);

        -- Recálculo por mudança da política de campo, retomável: uma linha por versão pedida, com a política aplicada,
        -- a base de comparação (a última aplicada por inteiro) e o último instrumento recalculado. Só um fica Running
        -- por vez; uma versão nova encerra o anterior como Superseded e herda a base dele.
        CREATE TABLE field_policy_recalculation (
            policy_version integer PRIMARY KEY,
            policy jsonb NOT NULL,
            baseline jsonb NOT NULL,
            status text NOT NULL,
            last_instrument_id uuid NULL,
            requested_at timestamptz NOT NULL,
            finished_at timestamptz NULL,
            CONSTRAINT ck_field_policy_recalculation_status CHECK (
                status IN ('Running', 'Completed', 'Superseded')),
            CONSTRAINT ck_field_policy_recalculation_finished CHECK (
                (status = 'Running') = (finished_at IS NULL))
        );

        CREATE UNIQUE INDEX ux_field_policy_recalculation_running
            ON field_policy_recalculation ((status))
            WHERE status = 'Running';

        -- Comparação do claim Shadow, que fica fora da survivorship, com o valor ativo.
        CREATE TABLE shadow_divergence (
            divergence_id uuid PRIMARY KEY,
            instrument_id uuid NOT NULL REFERENCES instrument (instrument_id),
            path text NOT NULL,
            active_value jsonb NOT NULL,
            shadow_value jsonb NOT NULL,
            source_id text NOT NULL,
            detected_at timestamptz NOT NULL,
            CONSTRAINT ck_shadow_divergence_path CHECK (length(btrim(path)) > 0),
            CONSTRAINT ck_shadow_divergence_source CHECK (length(btrim(source_id)) > 0)
        );

        CREATE INDEX ix_shadow_divergence_instrument_path
            ON shadow_divergence (instrument_id, path);

        -- O dq.resolved aplicado fica registrado para a reentrega não gravar outro claim da curadoria.
        CREATE TABLE applied_dq_resolved (
            event_id text PRIMARY KEY,
            applied_at timestamptz NOT NULL,
            CONSTRAINT ck_applied_dq_resolved_event CHECK (length(btrim(event_id)) > 0)
        );
        """;
}
