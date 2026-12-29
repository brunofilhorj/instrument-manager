using InstrumentManager.Contracts;
using InstrumentManager.Enrichment.Handlers;
using InstrumentManager.Enrichment.Outbox;
using InstrumentManager.Enrichment.Pipeline;
using InstrumentManager.Hosting;
using InstrumentManager.Messaging;
using InstrumentManager.Registry.Client;
using Npgsql;

namespace InstrumentManager.Enrichment;

public static class EnrichmentHostExtensions
{
    public const string ConnectionStringName = "Enrichment";

    public const string KafkaSection = "Enrichment:Kafka";

    /// <summary>Without <c>BaseAddress</c>, the types and policies are the ones in the code.</summary>
    public const string RegistrySection = "Enrichment:Registry";

    public const string ReceivedConsumerGroup = "im.enrichment.received";

    public const string DecisionConsumerGroup = "im.enrichment.dq";

    /// <summary>
    /// Validates, decides and applies the enrichment items. With <c>Enrichment:Kafka:Enabled</c> it reads
    /// <c>im.enrichment.received.v1</c> and the decisions in <c>im.dq.v1</c>, and publishes its outbox; without it, the outbox goes to the log.
    /// </summary>
    public static IServiceCollection AddEnrichment(
        this IServiceCollection services,
        IConfiguration configuration,
        string environmentName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);

        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Connection string '{ConnectionStringName}' ausente.");

        var kafka = configuration.GetValue<bool>($"{KafkaSection}:Enabled")
            ? KafkaOptions.From(configuration.GetSection(KafkaSection))
            : null;

        services.AddSingleton(TimeProvider.System);
        AddRegistry(services, configuration, kafka);
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<EnrichmentHandlers>();
        services.AddSingleton<EnrichmentPipeline>();
        services.AddSingleton<OutboxDispatcher>();
        services.AddSingleton<ApprovalQueueMetrics>();
        services.AddInstrumentManagerHealth();
        services.AddHostedService<EnrichmentDatabaseInitializer>();
        services.AddHostedService<OutboxWorker>();
        services.AddHostedService<ApprovalQueueWorker>();
        AddKafka(services, kafka);
        return services;
    }

    private static void AddRegistry(IServiceCollection services, IConfiguration configuration, KafkaOptions? kafka)
    {
        var options = RegistryClientOptions.From(configuration.GetSection(RegistrySection));
        if (options is null)
        {
            services
                .AddRegistryCollectionCodeDefault(RegistryItems.EnrichmentTypes)
                .AddRegistryCollectionCodeDefault(RegistryItems.EnrichmentPolicies);
            return;
        }

        services
            .AddRegistryClient(options, kafka)
            .AddRegistryCollection(RegistryItems.EnrichmentTypes)
            .AddRegistryCollection(RegistryItems.EnrichmentPolicies);
    }

    private static void AddKafka(IServiceCollection services, KafkaOptions? kafka)
    {
        if (kafka is null)
        {
            services.AddSingleton<IOutboxPublisher, LoggingOutboxPublisher>();
            return;
        }

        services.AddKafkaMessaging(kafka);
        services.AddSingleton<IOutboxPublisher, KafkaOutboxPublisher>();
        services.AddKafkaConsumer<EnrichmentReceived, EnrichmentReceivedHandler>(new KafkaConsumerOptions
        {
            Topic = Topics.EnrichmentReceived,
            GroupId = ReceivedConsumerGroup,
        });
        services.AddKafkaConsumer<object, EnrichmentDecisionHandler>(new KafkaConsumerOptions
        {
            Topic = Topics.Dq,
            GroupId = DecisionConsumerGroup,
        });
    }
}
