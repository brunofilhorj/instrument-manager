namespace InstrumentManager.Quality.Persistence;

/// <summary>Etapa de SLA atingida na issue e o histórico de escalonamento.</summary>
public static class QualityMigrationV002
{
    public const int Version = 2;

    public const string Name = "issue_sla_stage";

    public static string Up { get; } =
        """
        ALTER TABLE issue
            ADD COLUMN sla_stage text NULL;

        ALTER TABLE issue
            ADD CONSTRAINT ck_issue_sla_stage CHECK (
                sla_stage IS NULL OR sla_stage IN ('Warning', 'Owner', 'Alert'));

        ALTER TABLE issue_event
            DROP CONSTRAINT ck_issue_event_action;

        ALTER TABLE issue_event
            ADD CONSTRAINT ck_issue_event_action CHECK (
                action IN ('Opened', 'ConflictObserved', 'Assigned', 'Resolved', 'Dismissed', 'Escalated'));
        """;
}
