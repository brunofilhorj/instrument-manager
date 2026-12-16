namespace InstrumentManager.Messaging;

/// <summary>
/// Convenção da DLQ (design da Fase 1, decisão 6): <c>&lt;tópico&gt;.dlq</c>, com a chave original.
/// </summary>
public static class DeadLetterTopic
{
    public const string Suffix = ".dlq";

    public static string For(string topic) => topic + Suffix;
}
