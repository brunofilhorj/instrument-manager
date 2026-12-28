using System.Text.Json.Serialization;
using InstrumentManager.ApiDocs;
using InstrumentManager.Auth;
using InstrumentManager.Admin.Api.Activation;
using InstrumentManager.Admin.Api.EventLog;
using InstrumentManager.Admin.Api.Outbox;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using Npgsql;

namespace InstrumentManager.Admin.Api;

public static class AdminServiceCollectionExtensions
{
    public const string ConnectionStringName = "Admin";

    public const string KafkaSection = "Admin:Kafka";

    public static IServiceCollection AddAdminApi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddProblemDetails();
        services.AddInstrumentManagerApiDocs();
        services.AddInstrumentManagerAuth(configuration, environment);
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(provider => NpgsqlDataSource.Create(ConnectionString(provider.GetRequiredService<IConfiguration>())));
        services.AddSingleton<RegistryStore>();
        services.AddSingleton<DueVersionActivator>();
        AddOutboxPublisher(services, configuration);
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<AdminDatabaseInitializer>();
        services.AddHostedService<ActivationWorker>();
        services.AddHostedService<OutboxWorker>();
        AddEventLog(services, configuration);
        return services;
    }

    /// <summary>Topics recorded in the event log (decision 25). <c>instrument.state</c> and the candidate stay out.</summary>
    public static readonly IReadOnlyList<string> EventLogTopics = [Topics.Admin, Topics.Dq, Topics.InstrumentEvents, Topics.Ingest];

    /// <summary>
    /// The log is read from the database in any case; with <c>Admin:Kafka:Enabled</c>, the Admin.Api also
    /// consumes the topics that feed it.
    /// </summary>
    private static void AddEventLog(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EventLogOptions>()
            .Bind(configuration.GetSection(EventLogOptions.Section))
            .Validate(options => options.RetentionDays > 0, "Admin:EventLog:RetentionDays deve ser maior que zero.")
            .ValidateOnStart();
        services.AddSingleton<EventLogStore>();
        services.AddHostedService<EventLogRetentionWorker>();
        if (!configuration.GetValue<bool>($"{KafkaSection}:Enabled"))
            return;

        foreach (var topic in EventLogTopics)
            services.AddKafkaConsumer<object, EventLogHandler>(new KafkaConsumerOptions
            {
                Topic = topic,
                GroupId = EventLogOptions.ConsumerGroup,
            });
    }

    /// <summary>
    /// Com <c>Admin:Kafka:Enabled</c>, os eventos vão para o <c>im.admin.v1</c>; sem ele, para o log.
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
