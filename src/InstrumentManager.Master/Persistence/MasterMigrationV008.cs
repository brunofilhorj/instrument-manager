namespace InstrumentManager.Master.Persistence;

/// <summary>
/// O <c>dq.resolved</c> aplicado fica registrado para a reentrega não gravar outro claim da curadoria.
/// </summary>
public static class MasterMigrationV008
{
    public const int Version = 8;

    public const string Name = "applied_dq_resolved";

    public static string Up { get; } =
        """
        CREATE TABLE applied_dq_resolved (
            event_id text PRIMARY KEY,
            applied_at timestamptz NOT NULL,
            CONSTRAINT ck_applied_dq_resolved_event CHECK (length(btrim(event_id)) > 0)
        );
        """;
}
