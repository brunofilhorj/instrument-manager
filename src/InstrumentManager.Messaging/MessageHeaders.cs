namespace InstrumentManager.Messaging;

/// <summary>
/// Nomes dos cabeçalhos Kafka. Os do envelope permitem rotear e deduplicar sem desserializar o valor;
/// os da DLQ dizem de onde a mensagem veio e por que foi desviada.
/// </summary>
public static class MessageHeaders
{
    public const string EventId = "EventId";
    public const string Type = "Type";
    public const string SchemaVersion = "SchemaVersion";
    public const string CorrelationId = "CorrelationId";

    /// <summary>Prefixo dos cabeçalhos que a DLQ acrescenta; o replay os tira para devolver a mensagem como era.</summary>
    public const string DeadLetterPrefix = "dlq-";

    public const string DeadLetterReason = "dlq-reason";
    public const string DeadLetterTopic = "dlq-topic";
    public const string DeadLetterPartition = "dlq-partition";
    public const string DeadLetterOffset = "dlq-offset";
}
