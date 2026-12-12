namespace InstrumentManager.Normalizer.Persistence;

public static class NormalizerMigrationV001
{
    public const int Version = 1;

    public const string Name = "normalizer_processed";

    public static string Journal { get; } =
        """
        CREATE TABLE IF NOT EXISTS normalizer_schema_migrations (
            version integer PRIMARY KEY,
            name text NOT NULL,
            applied_at timestamptz NOT NULL DEFAULT now()
        );
        """;

    public static string Up { get; } =
        """
        CREATE TABLE normalizer_processed (
            batch_id text PRIMARY KEY,
            processed_at timestamptz NOT NULL,
            CONSTRAINT ck_normalizer_processed_batch CHECK (length(btrim(batch_id)) > 0)
        );
        """;
}
