using System.Text.Json.Serialization;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Messaging;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Notifications;
using InstrumentManager.Quality.Outbox;
using InstrumentManager.Quality.Persistence;
using InstrumentManager.Quality.Shadow;
using InstrumentManager.Quality.Sla;
using InstrumentManager.Registry.Client;
using Npgsql;

namespace InstrumentManager.Quality;

public static class QualityServiceCollectionExtensions
{
    public const string ConnectionStringName = "Quality";

    public const string KafkaSection = "Quality:Kafka";

    /// <summary>Seção do Registry no Quality. Sem <c>BaseAddress</c>, valem os padrões do código.</summary>
    public const string RegistrySection = "Quality:Registry";

    public const string ConsumerGroup = "im.quality.dq";

    /// <summary>
    /// API de curadoria, consumidor de <c>im.dq.v1</c>, outbox de <c>dq.resolved</c> e o job de SLA e frescor.
    /// Com <c>Quality:Kafka:Enabled</c>, o consumidor e a outbox usam o Kafka; sem ele, a outbox vai para o log.
    /// </summary>
    public static IServiceCollection AddQuality(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var environmentName = configuration["DOTNET_ENVIRONMENT"]
            ?? configuration["ASPNETCORE_ENVIRONMENT"]
            ?? "Production";

        services.AddProblemDetails();
        services.AddOpenApi();
        services.AddInstrumentManagerAuth(configuration, environment);
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddSingleton(TimeProvider.System);
        AddRegistry(services, configuration, environmentName);
        services.AddSingleton(provider => NpgsqlDataSource.Create(ConnectionString(provider.GetRequiredService<IConfiguration>())));
        services.AddSingleton<ConsumedEventStore>();
        services.AddSingleton<IssueStore>();
        services.AddSingleton<ShadowReportStore>();
        services.AddSingleton<NotificationStore>();
        services.AddSingleton<INotifier>(provider => provider.GetRequiredService<NotificationStore>());
        services.AddSingleton<DqEventHandler>();
        services.AddSingleton<IEventHandler<object>>(provider => provider.GetRequiredService<DqEventHandler>());
        services.AddSingleton<QualitySlaMetrics>();
        services.AddSingleton<SlaJob>();
        AddOutboxPublisher(services, configuration);
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<QualityDatabaseInitializer>();
        services.AddHostedService<OutboxWorker>();
        services.AddHostedService<SlaWorker>();
        if (configuration.GetValue<bool>($"{KafkaSection}:Enabled"))
            AddDqConsumer(services, configuration);

        return services;
    }

    /// <summary>
    /// SLA de curadoria e perfis de fonte vêm do Registry (decisões 11 e 18). Sem Registry, o job usa os padrões do código.
    /// </summary>
    private static void AddRegistry(IServiceCollection services, IConfiguration configuration, string environmentName)
    {
        var nelogica = RegistryItems.SourceProfile(RegistryDefaults.NelogicaProfileForEnvironment(environmentName));
        var options = RegistryClientOptions.From(configuration.GetSection(RegistrySection));
        if (options is null)
        {
            services
                .AddRegistryCodeDefault(RegistryItems.CurationSla)
                .AddRegistryCodeDefault(RegistryItems.InoaProfile)
                .AddRegistryCodeDefault(nelogica);
            return;
        }

        var kafka = configuration.GetValue<bool>($"{KafkaSection}:Enabled")
            ? KafkaOptions.From(configuration.GetSection(KafkaSection))
            : null;
        services
            .AddRegistryClient(options, kafka)
            .AddRegistryConfig(RegistryItems.CurationSla)
            .AddRegistryConfig(RegistryItems.InoaProfile)
            .AddRegistryConfig(nelogica);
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
