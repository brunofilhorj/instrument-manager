using InstrumentManager.Domain;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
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
        services.AddSingleton<CandidateInbox>();
        services.AddSingleton<CandidateApplier>();
        services.AddHostedService<MasterDatabaseInitializer>();
        services.AddHostedService<MasterWorker>();
        return services;
    }
}
