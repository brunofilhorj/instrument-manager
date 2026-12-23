using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Intake;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Retention;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Messaging;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using Npgsql;

namespace InstrumentManager.Landing;

public static class LandingServiceCollectionExtensions
{
    /// <summary>Seção do Registry no Landing. Sem <c>BaseAddress</c>, valem os padrões do código.</summary>
    public const string RegistrySection = "Landing:Registry";

    /// <summary>Seção do Kafka no Landing. Sem <c>BootstrapServers</c>, o tópico de enriquecimento não é lido.</summary>
    public const string KafkaSection = "Landing:Kafka";

    public const string EnrichmentConsumerGroup = "im.landing.enrichment";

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
        var mappers = MapperRegistry.Discover();
        services.AddSingleton(mappers);
        services.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();
        services.AddSingleton<RawReceivedSourceContext>();
        services.AddSingleton<LandingProcessor>();
        services.AddSingleton<LandingPump>();
        services.AddSingleton<CurrentClaimBatches>();
        services.AddSingleton<LandingRetentionCleaner>();
        services.AddHostedService<LandingDatabaseInitializer>();
        services.AddHostedService<LandingWorker>();
        services.AddHostedService<LandingRetentionWorker>();
        AddDirectoryIntake(services, configuration, mappers);
        AddEnrichmentIntake(services, configuration);
        return services;
    }

    /// <summary>
    /// Retenção por fonte vem do Registry. Sem <c>BaseAddress</c>, o padrão do código
    /// (24 meses com mudança cadastral, 30 dias sem). O Landing não consome o <c>im.admin.v1</c> nesta fase.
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
    /// Liga a leitura de diretório só quando há fonte em <c>Landing:Sources</c>.
    /// Sem ela, o Landing recebe <c>raw.received</c> apenas de quem publicar na inbox.
    /// </summary>
    private static void AddDirectoryIntake(IServiceCollection services, IConfiguration configuration, MapperRegistry mappers)
    {
        var sources = FileSourceOptions.From(configuration, mappers);
        if (sources.Count == 0)
            return;

        foreach (var source in sources)
        {
            services.AddSingleton(provider => new FileInstrumentSource(
                source.SourceId,
                source.Directory,
                source.Format,
                provider.GetRequiredService<TimeProvider>()));
        }

        services.AddHostedService<DirectoryIntakeWorker>();
    }

    /// <summary>
    /// Entrada única de enriquecimento, para qualquer fonte e tipo. O offset só é confirmado com o item gravado.
    /// </summary>
    private static void AddEnrichmentIntake(IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(KafkaSection);
        if (string.IsNullOrWhiteSpace(section["BootstrapServers"]))
            return;

        services
            .AddKafkaMessaging(KafkaOptions.From(section))
            .AddKafkaConsumer<EnrichmentSubmission, EnrichmentIntakeHandler>(new KafkaConsumerOptions
            {
                Topic = Topics.EnrichmentInbound,
                GroupId = EnrichmentConsumerGroup,
            });
    }
}
