namespace InstrumentManager.Messaging;

/// <summary>
/// Um consumidor: tópico, grupo e a retentativa antes da DLQ (design da Fase 1, decisão 7).
/// </summary>
public sealed record KafkaConsumerOptions
{
    public required string Topic { get; init; }

    public required string GroupId { get; init; }

    /// <summary>Tentativas além da primeira antes de desviar para a DLQ.</summary>
    public int MaxRetryAttempts { get; init; } = 3;

    /// <summary>Espera antes da primeira retentativa; dobra a cada tentativa, com jitter.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(200);
}
