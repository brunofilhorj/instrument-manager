using InstrumentManager.Landing.Intake;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;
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
        AddDirectoryIntake(services, configuration["Landing:InputDirectory"]);
        return services;
    }

    /// <summary>
    /// Liga a leitura de diretório só quando <c>Landing:InputDirectory</c> está configurado.
    /// Sem ele, o Landing recebe <c>raw.received</c> apenas de quem publicar na inbox.
    /// </summary>
    private static void AddDirectoryIntake(IServiceCollection services, string? inputDirectory)
    {
        if (string.IsNullOrWhiteSpace(inputDirectory))
            return;

        services.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();
        services.AddSingleton(provider => new InoaFileSource(inputDirectory, provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<RawReceivedSourceContext>();
        services.AddHostedService<DirectoryIntakeWorker>();
    }
}
