using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Persistence;

public static class IdentityMigrationV001
{
    public const int Version = 1;

    public static string Journal { get; } =
        """
        CREATE TABLE IF NOT EXISTS schema_migrations (
            version integer PRIMARY KEY,
            name text NOT NULL,
            applied_at timestamptz NOT NULL DEFAULT now()
        );
        """;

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
            """;
    }

    private static string SqlList<T>(IEnumerable<T> values) where T : struct, Enum =>
        string.Join(", ", values.Select(value => $"'{value}'"));
}
