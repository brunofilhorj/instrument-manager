namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Índice dos lotes brutos. Guarda o hash cadastral e se ele mudou em relação ao último lote da mesma chave, e o
/// <c>traceparent</c> W3C do span que gravou o lote, de que o Normalizer abre o span dele como filho.
/// </summary>
public static class LandingMigrationV001
{
    public const int Version = 1;

    public const string Name = "raw_batches";

    public static string Up { get; } =
        """
        CREATE TABLE raw_batches (
            batch_id text PRIMARY KEY,
            source_id text NOT NULL,
            format text NOT NULL,
            content_hash text NOT NULL,
            object_uri text NOT NULL,
            size_bytes bigint NOT NULL,
            recorded_at timestamptz NOT NULL,
            cadastral_hash text NULL,
            cadastral_change boolean NULL,
            trace_parent text NULL,
            CONSTRAINT ck_raw_batches_batch_id CHECK (length(btrim(batch_id)) > 0),
            CONSTRAINT ck_raw_batches_source CHECK (length(btrim(source_id)) > 0),
            CONSTRAINT ck_raw_batches_format CHECK (length(btrim(format)) > 0),
            CONSTRAINT ck_raw_batches_hash CHECK (content_hash ~ '^[0-9a-f]{64}$'),
            CONSTRAINT ck_raw_batches_uri CHECK (length(btrim(object_uri)) > 0),
            CONSTRAINT ck_raw_batches_size CHECK (size_bytes >= 0),
            CONSTRAINT ck_raw_batches_cadastral_hash CHECK (
                cadastral_hash IS NULL OR cadastral_hash ~ '^[0-9a-f]{64}$')
        );

        CREATE INDEX ix_raw_batches_content_hash
            ON raw_batches (content_hash);
        """;
}
