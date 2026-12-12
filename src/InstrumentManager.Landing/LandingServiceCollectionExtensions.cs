using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Storage;
using Npgsql;

namespace InstrumentManager.Landing;

public static class LandingServiceCollectionExtensions
{
    public static IServiceCollection AddLanding(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Landing");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'Landing' ausente.");

        var storagePath = configuration["Landing:StoragePath"];
        if (string.IsNullOrWhiteSpace(storagePath))
            throw new InvalidOperationException("Landing:StoragePath ausente.");

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<IRawStorage>(_ => new LocalDiskRawStorage(storagePath));
        services.AddSingleton<IRawBatchStore, RawBatchStore>();
        services.AddSingleton<RawReceivedInbox>();
        services.AddSingleton<IRawReceivedInbox>(provider => provider.GetRequiredService<RawReceivedInbox>());
        services.AddSingleton<RawStoredChannel>();
        services.AddSingleton<IRawStoredPublisher>(provider => provider.GetRequiredService<RawStoredChannel>());
        services.AddSingleton<LandingProcessor>();
        services.AddSingleton<LandingPump>();
        services.AddHostedService<LandingDatabaseInitializer>();
        services.AddHostedService<LandingWorker>();
        return services;
    }
}
