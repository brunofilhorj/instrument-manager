using InstrumentManager.Domain;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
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
        if (string.Equals(configuration["Master:Kafka:Enabled"], "true", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IOutboxPublisher, KafkaOutboxPublisher>();
        else
            services.AddSingleton<IOutboxPublisher, LoggingOutboxPublisher>();
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<MasterDatabaseInitializer>();
        services.AddHostedService<MasterWorker>();
        services.AddHostedService<OutboxWorker>();
        services.AddHostedService<CandidateInboxRetentionWorker>();
        return services;
    }
}
