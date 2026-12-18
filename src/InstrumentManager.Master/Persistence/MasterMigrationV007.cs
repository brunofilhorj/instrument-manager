namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Keeps Shadow claims out of survivorship while persisting their comparison results.
/// </summary>
public static class MasterMigrationV007
{
    public const int Version = 7;

    public const string Name = "shadow_claims";

    public static string Up { get; } =
        """
        ALTER TABLE claim
            ADD COLUMN mode text NOT NULL DEFAULT 'Active',
            ADD CONSTRAINT ck_claim_mode CHECK (mode IN ('Active', 'Shadow'));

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
        """;
}
