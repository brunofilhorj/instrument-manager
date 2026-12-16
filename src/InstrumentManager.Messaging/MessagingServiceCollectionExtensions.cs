using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Messaging;

/// <summary>
/// Registro do Kafka num host: um produtor compartilhado, serialização JSON por padrão,
/// produtores tipados e consumidores como <see cref="Microsoft.Extensions.Hosting.BackgroundService"/>.
/// </summary>
public static class MessagingServiceCollectionExtensions
{
    public static IServiceCollection AddKafkaMessaging(this IServiceCollection services, KafkaOptions kafka)
    {
        services.TryAddSingleton(kafka);
        services.TryAddSingleton(_ => BuildProducer(kafka));
        services.TryAddSingleton<DeadLetterPublisher>();
        services.TryAddSingleton(typeof(IEventSerializer<>), typeof(JsonEventSerializer<>));
        services.TryAddSingleton(typeof(IEventProducer<>), typeof(KafkaEventProducer<>));
        return services;
    }

    public static IServiceCollection AddKafkaConsumer<TData, THandler>(
        this IServiceCollection services,
        KafkaConsumerOptions options)
        where THandler : class, IEventHandler<TData>
    {
        services.TryAddSingleton<IEventHandler<TData>, THandler>();
        services.AddHostedService(provider => new KafkaConsumerHost<TData>(
            provider.GetRequiredService<KafkaOptions>(),
            options,
            provider.GetRequiredService<IEventSerializer<TData>>(),
            provider.GetRequiredService<IEventHandler<TData>>(),
            provider.GetRequiredService<DeadLetterPublisher>(),
            provider.GetRequiredService<ILogger<KafkaConsumerHost<TData>>>()));
        return services;
    }

    /// <summary>
    /// Produtor idempotente com confirmação de todas as réplicas: uma retentativa interna não duplica a mensagem.
    /// </summary>
    public static IProducer<string, byte[]> BuildProducer(KafkaOptions kafka) =>
        new ProducerBuilder<string, byte[]>(new ProducerConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            Acks = Acks.All,
            EnableIdempotence = true,
        }).Build();
}
