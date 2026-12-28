using Confluent.Kafka;

namespace InstrumentManager.Messaging;

/// <summary>
/// Consumidores com commit manual: o offset só anda quando quem consome decide.
/// </summary>
internal static class KafkaConsumers
{
    public static IConsumer<string, byte[]> Create(KafkaOptions kafka, string groupId, bool reportEndOfPartition = false) =>
        new ConsumerBuilder<string, byte[]>(Config(kafka, groupId, reportEndOfPartition)).Build();

    /// <summary>
    /// Consumidor que vive tanto quanto o host. Os de vida curta não precisam do vigia: cada uso cria um cliente novo.
    /// </summary>
    public static IConsumer<string, byte[]> CreateWatched(KafkaOptions kafka, string groupId, BrokerlessClientWatchdog watchdog)
    {
        var config = Config(kafka, groupId, reportEndOfPartition: false);
        config.StatisticsIntervalMs = (int)BrokerlessClientWatchdog.StatisticsInterval.TotalMilliseconds;
        return new ConsumerBuilder<string, byte[]>(config).SetStatisticsHandler(watchdog.Inspect).Build();
    }

    private static ConsumerConfig Config(KafkaOptions kafka, string groupId, bool reportEndOfPartition) => new()
    {
        BootstrapServers = kafka.BootstrapServers,
        GroupId = groupId,
        AutoOffsetReset = AutoOffsetReset.Earliest,
        EnableAutoCommit = false,
        EnablePartitionEof = reportEndOfPartition,
    };
}
