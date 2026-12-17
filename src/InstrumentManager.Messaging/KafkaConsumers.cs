using Confluent.Kafka;

namespace InstrumentManager.Messaging;

/// <summary>
/// Consumidores com commit manual: o offset só anda quando quem consome decide.
/// </summary>
internal static class KafkaConsumers
{
    public static IConsumer<string, byte[]> Create(KafkaOptions kafka, string groupId, bool reportEndOfPartition = false) =>
        new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            GroupId = groupId,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            EnablePartitionEof = reportEndOfPartition,
        }).Build();
}
