using InstrumentManager.Domain;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Messaging;
using Npgsql;

namespace InstrumentManager.Master;

public static class MasterServiceCollectionExtensions
{
    public static IServiceCollection AddMaster(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Master");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'Master' ausente.");

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<ISurvivorshipEngine, SurvivorshipEngine>();
        services.AddSingleton(_ => SeededFieldPolicy.Load());
        services.AddSingleton<InstrumentReadProjector>();
        services.AddSingleton<CandidateApplier>();
        services.AddSingleton<CandidateInbox>();
        services.AddSingleton(CandidateInboxRetention.From(configuration));
        services.AddSingleton<CandidateInboxCleaner>();
        AddOutboxPublisher(services, configuration);
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<MasterDatabaseInitializer>();
        services.AddHostedService<MasterWorker>();
        services.AddHostedService<OutboxWorker>();
        services.AddHostedService<CandidateInboxRetentionWorker>();
        return services;
    }

    /// <summary>
    /// Com <c>Master:Kafka:Enabled</c>, a outbox vai para o Kafka; sem ele, para o log, como na Fase 0.
    /// </summary>
    private static void AddOutboxPublisher(IServiceCollection services, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>("Master:Kafka:Enabled"))
        {
            services.AddSingleton<IOutboxPublisher, LoggingOutboxPublisher>();
            return;
        }

        services.AddKafkaMessaging(KafkaOptions.From(configuration.GetSection("Master:Kafka")));
        services.AddSingleton<IOutboxPublisher, KafkaOutboxPublisher>();
    }
}
