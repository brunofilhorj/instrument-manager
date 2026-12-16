using Confluent.Kafka;
using Confluent.Kafka.Admin;
using InstrumentManager.Messaging;
using Testcontainers.Kafka;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Um broker Kafka por coleção. Cada teste cria os próprios tópicos (com a <c>.dlq</c>) para não enxergar os dos outros.
/// </summary>
public sealed class KafkaFixture : IAsyncLifetime
{
    private readonly KafkaContainer _container = new KafkaBuilder("confluentinc/cp-kafka:7.5.12").Build();

    public KafkaOptions Options => new() { BootstrapServers = _container.GetBootstrapAddress() };

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public async Task<string> CreateTopicWithDeadLetterAsync(string prefix)
    {
        var topic = $"{prefix}.{Guid.CreateVersion7():n}";
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Options.BootstrapServers }).Build();
        await admin.CreateTopicsAsync(
        [
            new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 },
            new TopicSpecification { Name = DeadLetterTopic.For(topic), NumPartitions = 1, ReplicationFactor = 1 },
        ]);
        return topic;
    }

    /// <summary>
    /// Lê as mensagens de um tópico desde o início, num grupo descartável, até juntar <paramref name="count"/> ou estourar o prazo.
    /// </summary>
    public IReadOnlyList<ConsumeResult<string, byte[]>> ReadFromStart(string topic, int count, TimeSpan timeout)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = Options.BootstrapServers,
            GroupId = "reader-" + Guid.CreateVersion7().ToString("n"),
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
        }).Build();
        consumer.Subscribe(topic);

        var messages = new List<ConsumeResult<string, byte[]>>();
        var deadline = DateTime.UtcNow + timeout;
        while (messages.Count < count && DateTime.UtcNow < deadline)
        {
            var result = consumer.Consume(TimeSpan.FromMilliseconds(200));
            if (result is not null)
                messages.Add(result);
        }

        consumer.Close();
        return messages;
    }
}

[CollectionDefinition(Name)]
public sealed class KafkaCollection : ICollectionFixture<KafkaFixture>
{
    public const string Name = "kafka";
}
