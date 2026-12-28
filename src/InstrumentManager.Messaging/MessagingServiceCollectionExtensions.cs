using Confluent.Kafka;
using Confluent.SchemaRegistry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Messaging;

/// <summary>
/// Registro do Kafka num host: um produtor compartilhado, serialização Avro com Schema Registry (ou JSON sem ele),
/// produtores tipados e consumidores como <see cref="Microsoft.Extensions.Hosting.BackgroundService"/>.
/// </summary>
public static class MessagingServiceCollectionExtensions
{
    public static IServiceCollection AddKafkaMessaging(this IServiceCollection services, KafkaOptions kafka)
    {
        services.TryAddSingleton(kafka);
        services.TryAddSingleton(provider => BuildWatchedProducer(
            kafka,
            new BrokerlessClientWatchdog(
                kafka,
                "producer",
                provider.GetRequiredService<ILogger<BrokerlessClientWatchdog>>(),
                TimeProvider.System)));
        services.TryAddSingleton<DeadLetterPublisher>();
        services.TryAddSingleton<DeadLetterReplayer>();
        services.TryAddSingleton<DeadLetterBacklog>();
        services.TryAddSingleton(TimeProvider.System);
        AddSerialization(services, kafka);
        services.TryAddSingleton(typeof(IEventProducer<>), typeof(KafkaEventProducer<>));
        return services;
    }

    /// <summary>
    /// Registra um consumidor com o próprio handler. O host pode ter vários com o mesmo <typeparamref name="TData"/>,
    /// um por tópico.
    /// </summary>
    public static IServiceCollection AddKafkaConsumer<TData, THandler>(
        this IServiceCollection services,
        KafkaConsumerOptions options)
        where THandler : class, IEventHandler<TData>
    {
        services.AddSingleton(options);
        services.TryAddSingleton<THandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DeadLetterMonitor>());
        // AddHostedService descartaria em silêncio o segundo consumidor do mesmo TData.
        services.AddSingleton<IHostedService>(provider => new KafkaConsumerHost<TData>(
            provider.GetRequiredService<KafkaOptions>(),
            options,
            provider.GetRequiredService<IEventSerializer<TData>>(),
            provider.GetRequiredService<THandler>(),
            provider.GetRequiredService<DeadLetterPublisher>(),
            provider.GetRequiredService<ILogger<KafkaConsumerHost<TData>>>()));
        return services;
    }

    /// <summary>
    /// Produtor idempotente com confirmação de todas as réplicas: uma retentativa interna não duplica a mensagem.
    /// </summary>
    public static IProducer<string, byte[]> BuildProducer(KafkaOptions kafka) =>
        new ProducerBuilder<string, byte[]>(ProducerSettings(kafka)).Build();

    /// <summary>
    /// O produtor do host, que vive tanto quanto ele: sem broker conhecido, o outbox pararia de publicar.
    /// </summary>
    private static IProducer<string, byte[]> BuildWatchedProducer(KafkaOptions kafka, BrokerlessClientWatchdog watchdog)
    {
        var config = ProducerSettings(kafka);
        config.StatisticsIntervalMs = (int)BrokerlessClientWatchdog.StatisticsInterval.TotalMilliseconds;
        return new ProducerBuilder<string, byte[]>(config).SetStatisticsHandler(watchdog.Inspect).Build();
    }

    private static ProducerConfig ProducerSettings(KafkaOptions kafka) => new()
    {
        BootstrapServers = kafka.BootstrapServers,
        Acks = Acks.All,
        EnableIdempotence = true,
    };

    private static void AddSerialization(IServiceCollection services, KafkaOptions kafka)
    {
        if (kafka.SchemaRegistryUrl is null)
        {
            services.TryAddSingleton(typeof(IEventSerializer<>), typeof(JsonEventSerializer<>));
            return;
        }

        services.TryAddSingleton<ISchemaRegistryClient>(
            _ => new CachedSchemaRegistryClient(new SchemaRegistryConfig { Url = kafka.SchemaRegistryUrl }));
        services.TryAddSingleton(typeof(IEventSerializer<>), typeof(AvroEventSerializer<>));
    }
}
