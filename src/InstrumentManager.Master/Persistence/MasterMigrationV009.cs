namespace InstrumentManager.Master.Persistence;

/// <summary>
/// <c>traceparent</c> W3C do span que gravou a linha da outbox (o consumo do candidate, por exemplo). O dispatcher
/// publica dentro de um span filho dele, e o evento segue no trace do lote (decisão 23). Sem tracing, nulo.
/// </summary>
public static class MasterMigrationV009
{
    public const int Version = 9;

    public const string Name = "outbox_trace_parent";

    public static string Up { get; } =
        """
        ALTER TABLE outbox ADD COLUMN trace_parent text NULL;
        """;
}
