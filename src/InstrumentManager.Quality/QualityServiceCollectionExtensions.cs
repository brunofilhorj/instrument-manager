using System.Text.Json.Serialization;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Notifications;
using InstrumentManager.Quality.Outbox;
using InstrumentManager.Quality.Persistence;
using InstrumentManager.Quality.Shadow;
using Npgsql;

namespace InstrumentManager.Quality;

public static class QualityServiceCollectionExtensions
{
    public const string ConnectionStringName = "Quality";

    public const string KafkaSection = "Quality:Kafka";

    public const string ConsumerGroup = "im.quality.dq";

    /// <summary>
    /// API de curadoria, consumidor de <c>im.dq.v1</c> e outbox de <c>dq.resolved</c>.
    /// Com <c>Quality:Kafka:Enabled</c>, o consumidor e a outbox usam o Kafka; sem ele, a outbox vai para o log.
    /// </summary>
    public static IServiceCollection AddQuality(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddProblemDetails();
        services.AddOpenApi();
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(provider => NpgsqlDataSource.Create(ConnectionString(provider.GetRequiredService<IConfiguration>())));
        services.AddSingleton<ConsumedEventStore>();
        services.AddSingleton<IssueStore>();
        services.AddSingleton<ShadowReportStore>();
        services.AddSingleton<NotificationStore>();
        services.AddSingleton<INotifier>(provider => provider.GetRequiredService<NotificationStore>());
        services.AddSingleton<DqEventHandler>();
        services.AddSingleton<IEventHandler<object>>(provider => provider.GetRequiredService<DqEventHandler>());
        AddOutboxPublisher(services, configuration);
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<QualityDatabaseInitializer>();
        services.AddHostedService<OutboxWorker>();
        if (configuration.GetValue<bool>($"{KafkaSection}:Enabled"))
            AddDqConsumer(services, configuration);

        return services;
    }

    private static void AddDqConsumer(IServiceCollection services, IConfiguration configuration) =>
        services
            .AddKafkaMessaging(KafkaOptions.From(configuration.GetSection(KafkaSection)))
            .AddKafkaConsumer<object, DqEventHandler>(new KafkaConsumerOptions
            {
                Topic = Topics.Dq,
                GroupId = ConsumerGroup,
            });

    /// <summary>
    /// Com <c>Quality:Kafka:Enabled</c>, <c>dq.resolved</c> vai para o <c>im.dq.v1</c>; sem ele, para o log.
    /// </summary>
    private static void AddOutboxPublisher(IServiceCollection services, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>($"{KafkaSection}:Enabled"))
        {
            services.AddSingleton<IOutboxPublisher, LoggingOutboxPublisher>();
            return;
        }

        services.AddKafkaMessaging(KafkaOptions.From(configuration.GetSection(KafkaSection)));
        services.AddSingleton<IOutboxPublisher, KafkaOutboxPublisher>();
    }

    private static string ConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Connection string '{ConnectionStringName}' ausente.");

        return connectionString;
    }
}
