namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// A quarentena guarda os identificadores do conflito para a decisão reatribuir o alias.
/// O <c>dq.resolved</c> aplicado fica em tabela própria: o Master já usa <c>applied_dq_resolved</c> no mesmo banco.
/// </summary>
public static class IdentityMigrationV004
{
    public const int Version = 4;

    public const string Name = "identity_decision";

    public static string Up { get; } =
        """
        ALTER TABLE quarantine
            ADD COLUMN identifiers jsonb NOT NULL DEFAULT '[]'::jsonb,
            ADD COLUMN resolved_at timestamptz NULL,
            ADD COLUMN issue_id text NULL,
            ADD COLUMN decision text NULL,
            ADD COLUMN target_instrument_id uuid NULL;

        ALTER TABLE quarantine
            ADD CONSTRAINT ck_quarantine_identifiers CHECK (jsonb_typeof(identifiers) = 'array'),
            ADD CONSTRAINT ck_quarantine_issue_id CHECK (issue_id IS NULL OR length(btrim(issue_id)) > 0),
            ADD CONSTRAINT ck_quarantine_decision CHECK (decision IS NULL OR length(btrim(decision)) > 0);

        CREATE INDEX ix_quarantine_open
            ON quarantine (recorded_at)
            WHERE resolved_at IS NULL;

        CREATE TABLE normalizer_applied_dq_resolved (
            event_id text PRIMARY KEY,
            applied_at timestamptz NOT NULL,
            CONSTRAINT ck_normalizer_applied_dq_resolved_event CHECK (length(btrim(event_id)) > 0)
        );
        """;
}
