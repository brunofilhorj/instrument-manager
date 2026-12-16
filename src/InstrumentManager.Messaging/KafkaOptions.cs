namespace InstrumentManager.Messaging;

/// <summary>
/// Conexão com o Kafka compartilhada pelo produtor e pelos consumidores de um host.
/// </summary>
public sealed record KafkaOptions
{
    public required string BootstrapServers { get; init; }

    /// <summary>
    /// URL do Confluent Schema Registry. Com ela, os envelopes vão em Avro; sem ela, em JSON.
    /// </summary>
    public string? SchemaRegistryUrl { get; init; }
}
