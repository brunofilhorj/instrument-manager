using Microsoft.Extensions.Configuration;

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

    /// <summary>
    /// Lê <c>BootstrapServers</c> e <c>SchemaRegistryUrl</c> da seção do host (por exemplo, <c>Master:Kafka</c>).
    /// </summary>
    public static KafkaOptions From(IConfigurationSection section) => new()
    {
        BootstrapServers = string.IsNullOrWhiteSpace(section["BootstrapServers"])
            ? throw new InvalidOperationException($"{section.Path}:BootstrapServers ausente.")
            : section["BootstrapServers"]!,
        SchemaRegistryUrl = string.IsNullOrWhiteSpace(section["SchemaRegistryUrl"]) ? null : section["SchemaRegistryUrl"],
    };
}
