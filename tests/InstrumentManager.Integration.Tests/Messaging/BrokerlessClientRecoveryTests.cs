using System.Diagnostics;
using Confluent.Kafka;
using InstrumentManager.Messaging;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Clientes de verdade que perdem todos os brokers numa resposta de Metadata vazia. Com a configuração dos hosts a
/// perda definitiva é uma corrida; <c>metadata.recovery.strategy=none</c> leva ao mesmo estado todas as vezes.
/// </summary>
[Collection(KafkaCollection.Name)]
public sealed class BrokerlessClientRecoveryTests(KafkaFixture kafka) : IDisposable
{
    private const string RestoredMessage = "bootstrap servers restored";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(200);

    private readonly ShuttingDownBrokerProxy _proxy = new(kafka.Options.BootstrapServers);
    private readonly RecordingLoggerProvider _logs = new();

    public void Dispose()
    {
        _proxy.Dispose();
        _logs.Dispose();
    }

    [Fact]
    public async Task Consumer_left_without_brokers_receives_messages_again()
    {
        var topic = await kafka.CreateTopicWithDeadLetterAsync("brokerless-consumer");
        var group = "group-" + topic;
        using var direct = MessagingServiceCollectionExtensions.BuildProducer(kafka.Options);
        using var consumer = new ConsumerBuilder<string, byte[]>(Unrecoverable(new ConsumerConfig
        {
            GroupId = group,
            AutoOffsetReset = AutoOffsetReset.Earliest,
        })).SetStatisticsHandler(Watchdog(group).Inspect).Build();
        consumer.Subscribe(topic);
        await direct.ProduceAsync(topic, new() { Key = "before", Value = [] });
        Assert.Equal("before", Poll(consumer, () => false)?.Message.Key);

        _proxy.HidesBrokers = true;
        Poll(consumer, WasRestored);
        _proxy.HidesBrokers = false;
        await direct.ProduceAsync(topic, new() { Key = "after", Value = [] });

        Assert.True(WasRestored());
        Assert.Equal("after", Poll(consumer, () => false)?.Message.Key);
        consumer.Close();
    }

    [Fact]
    public async Task Producer_left_without_brokers_delivers_what_was_queued()
    {
        var topic = await kafka.CreateTopicWithDeadLetterAsync("brokerless-producer");
        using var producer = new ProducerBuilder<string, byte[]>(Unrecoverable(new ProducerConfig
        {
            Acks = Acks.All,
            EnableIdempotence = true,
        })).SetStatisticsHandler(Watchdog("producer").Inspect).Build();
        await producer.ProduceAsync(topic, new() { Key = "before", Value = [] });

        _proxy.HidesBrokers = true;
        await WaitForAsync(WasRestored);
        var queued = producer.ProduceAsync(topic, new() { Key = "queued", Value = [] });
        _proxy.HidesBrokers = false;
        await queued.WaitAsync(Timeout);

        Assert.Equal(["before", "queued"], kafka.ReadFromStart(topic, 2, Timeout).Select(message => message.Message.Key));
    }

    private TConfig Unrecoverable<TConfig>(TConfig config)
        where TConfig : ClientConfig
    {
        config.BootstrapServers = _proxy.BootstrapServers;
        config.StatisticsIntervalMs = (int)Fast.TotalMilliseconds;
        config.TopicMetadataRefreshIntervalMs = (int)Fast.TotalMilliseconds;
        config.Set("metadata.recovery.strategy", "none");
        return config;
    }

    private BrokerlessClientWatchdog Watchdog(string client) =>
        new(new KafkaOptions { BootstrapServers = _proxy.BootstrapServers }, client, _logs.CreateLogger("watchdog"), TimeProvider.System, Fast);

    private bool WasRestored() =>
        _logs.Messages.Any(message => message.Contains(RestoredMessage, StringComparison.Ordinal));

    /// <summary>As estatísticas do consumidor só chegam ao vigia de dentro do <c>Consume</c>.</summary>
    private static ConsumeResult<string, byte[]>? Poll(IConsumer<string, byte[]> consumer, Func<bool> until)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < Timeout && !until())
        {
            if (consumer.Consume(Fast) is { } result)
                return result;
        }

        return null;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(elapsed.Elapsed < Timeout, "The watchdog did not act in time.");
            await Task.Delay(Fast);
        }
    }
}
