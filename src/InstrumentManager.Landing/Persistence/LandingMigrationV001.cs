namespace InstrumentManager.Landing.Persistence;

public static class LandingMigrationV001
{
    public const int Version = 1;

    public const string Name = "raw_batches";

    public static string Journal { get; } =
        """
        CREATE TABLE IF NOT EXISTS landing_schema_migrations (
            version integer PRIMARY KEY,
            name text NOT NULL,
            applied_at timestamptz NOT NULL DEFAULT now()
        );
        """;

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
            CONSTRAINT ck_raw_batches_batch_id CHECK (length(btrim(batch_id)) > 0),
            CONSTRAINT ck_raw_batches_source CHECK (length(btrim(source_id)) > 0),
            CONSTRAINT ck_raw_batches_format CHECK (length(btrim(format)) > 0),
            CONSTRAINT ck_raw_batches_hash CHECK (content_hash ~ '^[0-9a-f]{64}$'),
            CONSTRAINT ck_raw_batches_uri CHECK (length(btrim(object_uri)) > 0),
            CONSTRAINT ck_raw_batches_size CHECK (size_bytes >= 0)
        );

        CREATE INDEX ix_raw_batches_content_hash
            ON raw_batches (content_hash);
        """;
}
