using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Confluent.SchemaRegistry;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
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
    /// Com <paramref name="key"/>, só as mensagens dessa chave contam.
    /// </summary>
    public IReadOnlyList<ConsumeResult<string, byte[]>> ReadFromStart(string topic, int count, TimeSpan timeout, string? key = null)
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
            if (result is not null && (key is null || result.Message.Key == key))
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
