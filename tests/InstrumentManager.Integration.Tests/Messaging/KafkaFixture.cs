using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Confluent.SchemaRegistry;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using Testcontainers.Kafka;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Um broker Kafka e um Confluent Schema Registry por coleção. Cada teste cria os próprios tópicos
/// (com a <c>.dlq</c>) para não enxergar os dos outros.
/// </summary>
public sealed class KafkaFixture : IAsyncLifetime
{
    private const int SchemaRegistryPort = 8081;

    /// <summary>Os tópicos que o <c>kafka-init</c> do compose cria, cada um com a sua <c>.dlq</c>.</summary>
    private static readonly string[] ProductionTopics =
    [
        Topics.InstrumentCandidate, Topics.InstrumentEvents, Topics.InstrumentState, Topics.Dq, Topics.Admin, Topics.Ingest,
        Topics.EnrichmentInbound, Topics.EnrichmentReceived, Topics.EnrichmentEvents,
    ];

    private readonly KafkaContainer _kafka = new KafkaBuilder("confluentinc/cp-kafka:7.5.12").Build();
    private IContainer? _schemaRegistry;

    public KafkaOptions Options => new()
    {
        BootstrapServers = _kafka.GetBootstrapAddress(),
        SchemaRegistryUrl = SchemaRegistryUrl,
    };

    public string SchemaRegistryUrl =>
        $"http://{_schemaRegistry!.Hostname}:{_schemaRegistry.GetMappedPublicPort(SchemaRegistryPort)}";

    public async Task InitializeAsync()
    {
        await _kafka.StartAsync();
        await CreateTopicsAsync(ProductionTopics.SelectMany(topic => new[] { topic, DeadLetterTopic.For(topic) }));
        _schemaRegistry = BuildSchemaRegistry();
        await _schemaRegistry.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_schemaRegistry is not null)
            await _schemaRegistry.DisposeAsync();
        await _kafka.DisposeAsync();
    }

    public ISchemaRegistryClient CreateSchemaRegistryClient() =>
        new CachedSchemaRegistryClient(new SchemaRegistryConfig { Url = SchemaRegistryUrl });

    /// <summary>
    /// O registry fala com o broker pelo listener interno (porta 9093), pelo IP do contêiner do Kafka.
    /// </summary>
    private IContainer BuildSchemaRegistry() =>
        new ContainerBuilder("confluentinc/cp-schema-registry:7.7.1")
            .WithEnvironment("SCHEMA_REGISTRY_HOST_NAME", "schema-registry")
            .WithEnvironment("SCHEMA_REGISTRY_LISTENERS", $"http://0.0.0.0:{SchemaRegistryPort}")
            .WithEnvironment("SCHEMA_REGISTRY_KAFKASTORE_BOOTSTRAP_SERVERS", $"PLAINTEXT://{_kafka.IpAddress}:9093")
            .WithPortBinding(SchemaRegistryPort, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                request => request.ForPort(SchemaRegistryPort).ForPath("/subjects")))
            .Build();

    public async Task<string> CreateTopicWithDeadLetterAsync(string prefix)
    {
        var topic = $"{prefix}.{Guid.CreateVersion7():n}";
        await CreateTopicsAsync([topic, DeadLetterTopic.For(topic)]);
        return topic;
    }

    private async Task CreateTopicsAsync(IEnumerable<string> topics)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = _kafka.GetBootstrapAddress() }).Build();
        await admin.CreateTopicsAsync(
            topics.Select(topic => new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 }));
    }

    /// <summary>
    /// Lê as mensagens de um tópico desde o início, num grupo descartável, até juntar <paramref name="count"/> ou estourar o prazo.
    /// Com <paramref name="key"/>, só as mensagens dessa chave contam.
    /// </summary>
    public IReadOnlyList<ConsumeResult<string, byte[]>> ReadFromStart(string topic, int count, TimeSpan timeout, string? key = null) =>
        ReadMatching(topic, count, timeout, candidate => key is null || candidate == key);

    /// <summary>
    /// Lê as mensagens de um tópico desde o início, como a outra sobrecarga, contando só as chaves de <paramref name="keys"/>.
    /// </summary>
    public IReadOnlyList<ConsumeResult<string, byte[]>> ReadFromStart(
        string topic,
        int count,
        TimeSpan timeout,
        IReadOnlySet<string> keys) =>
        ReadMatching(topic, count, timeout, keys.Contains);

    private IReadOnlyList<ConsumeResult<string, byte[]>> ReadMatching(
        string topic,
        int count,
        TimeSpan timeout,
        Func<string, bool> matches)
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
            if (result is not null && matches(result.Message.Key))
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
