namespace InstrumentManager.Messaging;

/// <summary>
/// Conexão com o Kafka compartilhada pelo produtor e pelos consumidores de um host.
/// </summary>
public sealed record KafkaOptions
{
    public required string BootstrapServers { get; init; }
}
