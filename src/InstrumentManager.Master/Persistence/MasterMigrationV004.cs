namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Modelo de leitura da Query API. É uma projeção do Master gravada na mesma transação do outbox.
/// Não tem chave estrangeira para o modelo de escrita: a Query lê só estas tabelas.
/// </summary>
public static class MasterMigrationV004
{
    public const int Version = 4;

    public const string Name = "instrument_read";

    public static string Up { get; } =
        """
        CREATE TABLE instrument_read (
            instrument_id uuid PRIMARY KEY,
            kind text NOT NULL,
            status text NOT NULL,
            version bigint NOT NULL,
            held_paths text[] NOT NULL,
            projected_at timestamptz NOT NULL,
            CONSTRAINT ck_instrument_read_version CHECK (version >= 0)
        );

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
        """;
}
