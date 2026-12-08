namespace InstrumentManager.Normalizer.Persistence;

public static class IdentityMigrationV002
{
    public const int Version = 2;

    public const string Name = "identity_resolution";

    public static string Up { get; } =
        """
        ALTER TABLE instrument ADD COLUMN segment text NULL;

        CREATE TABLE quarantine (
            quarantine_id uuid PRIMARY KEY,
            source_system text NOT NULL,
            reason text NOT NULL,
            instrument_ids uuid[] NOT NULL,
            recorded_at timestamptz NOT NULL,
            CONSTRAINT ck_quarantine_source CHECK (length(btrim(source_system)) > 0),
            CONSTRAINT ck_quarantine_reason CHECK (length(btrim(reason)) > 0)
        );

        CREATE TABLE pending_references (
            pending_id uuid PRIMARY KEY,
            source_system text NOT NULL,
            kind text NOT NULL,
            identifiers jsonb NOT NULL,
            recorded_at timestamptz NOT NULL,
            CONSTRAINT ck_pending_source CHECK (length(btrim(source_system)) > 0),
            CONSTRAINT ck_pending_kind CHECK (length(btrim(kind)) > 0)
        );
        """;
}
