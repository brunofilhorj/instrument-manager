namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// <c>traceparent</c> W3C do span que gravou o lote. O Normalizer abre o span dele como filho, e o lote vira
/// um trace só do Landing à publicação (decisão 23). Lotes anteriores e gravados sem tracing ficam com nulo.
/// </summary>
public static class LandingMigrationV003
{
    public const int Version = 3;

    public const string Name = "raw_batches_trace_parent";

    public static string Up { get; } =
        """
        ALTER TABLE raw_batches ADD COLUMN trace_parent text NULL;
        """;
}
