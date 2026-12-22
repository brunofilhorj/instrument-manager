using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Intake;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Retention;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Sources.Nelogica;
using Npgsql;

namespace InstrumentManager.Landing;

public static class LandingServiceCollectionExtensions
{
    /// <summary>Seção do Registry no Landing. Sem <c>BaseAddress</c>, valem os padrões do código.</summary>
    public const string RegistrySection = "Landing:Registry";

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
        AddRegistry(services, configuration);
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<IRawStorage>(_ => new LocalDiskRawStorage(storagePath));
        services.AddSingleton<IRawBatchStore, RawBatchStore>();
        services.AddSingleton<RawReceivedInbox>();
        services.AddSingleton<IRawReceivedInbox>(provider => provider.GetRequiredService<RawReceivedInbox>());
        services.AddSingleton<RawStoredChannel>();
        services.AddSingleton<IRawStoredPublisher>(provider => provider.GetRequiredService<RawStoredChannel>());
        services.AddSingleton(MapperRegistry.Discover());
        services.AddSingleton<LandingProcessor>();
        services.AddSingleton<LandingPump>();
        services.AddSingleton<CurrentClaimBatches>();
        services.AddSingleton<LandingRetentionCleaner>();
        services.AddHostedService<LandingDatabaseInitializer>();
        services.AddHostedService<LandingWorker>();
        services.AddHostedService<LandingRetentionWorker>();
        AddDirectoryIntake(services, configuration);
        return services;
    }

    /// <summary>
    /// Retenção por fonte vem do Registry. Sem <c>BaseAddress</c>, o padrão do código
    /// (24 meses com mudança cadastral, 30 dias sem). O Landing não consome Kafka nesta fase.
    /// </summary>
    private static void AddRegistry(IServiceCollection services, IConfiguration configuration)
    {
        var options = RegistryClientOptions.From(configuration.GetSection(RegistrySection));
        if (options is null)
        {
            services.AddRegistryCodeDefault(RegistryItems.RetentionPolicy);
            return;
        }

        services
            .AddRegistryClient(options)
            .AddRegistryConfig(RegistryItems.RetentionPolicy);
    }

    /// <summary>
    /// Liga a leitura de diretório só quando ao menos uma entrada por fonte está configurada.
    /// Sem ele, o Landing recebe <c>raw.received</c> apenas de quem publicar na inbox.
    /// </summary>
    private static void AddDirectoryIntake(IServiceCollection services, IConfiguration configuration)
    {
        var inoaDirectory = configuration["Landing:InputDirectories:inoa"]
            ?? configuration["Landing:InputDirectory"];
        var nelogicaDirectory = configuration["Landing:InputDirectories:nelogica"];
        if (string.IsNullOrWhiteSpace(inoaDirectory) && string.IsNullOrWhiteSpace(nelogicaDirectory))
            return;

        services.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();
        services.AddSingleton<RawReceivedSourceContext>();
        if (!string.IsNullOrWhiteSpace(inoaDirectory))
            services.AddSingleton<IFileInstrumentSource>(provider =>
                new InoaFileSource(inoaDirectory, provider.GetRequiredService<TimeProvider>()));
        if (!string.IsNullOrWhiteSpace(nelogicaDirectory))
            services.AddSingleton<IFileInstrumentSource>(provider =>
                new NelogicaFileSource(nelogicaDirectory, provider.GetRequiredService<TimeProvider>()));
        services.AddHostedService<DirectoryIntakeWorker>();
    }
}
