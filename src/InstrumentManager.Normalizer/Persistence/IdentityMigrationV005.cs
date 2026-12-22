namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// <c>traceparent</c> W3C do span que gravou a linha da <c>normalizer_outbox</c>. O dispatcher publica dentro de
/// um span filho dele, e o evento segue no trace do lote (decisão 23). Linhas sem tracing ficam com nulo.
/// </summary>
public static class IdentityMigrationV005
{
    public const int Version = 5;

    public const string Name = "normalizer_outbox_trace_parent";

    public static string Up { get; } =
        """
        ALTER TABLE normalizer_outbox ADD COLUMN trace_parent text NULL;
        """;
}
