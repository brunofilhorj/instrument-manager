using InstrumentManager.Contracts;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Messaging;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Outbox;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Sources.Nelogica;
using Npgsql;

namespace InstrumentManager.Normalizer;

public static class NormalizerServiceCollectionExtensions
{
    /// <summary>Seção do Registry no Normalizer. Sem <c>BaseAddress</c>, vale o perfil do código, como na Fase 0.</summary>
    public const string RegistrySection = "Normalizer:Registry";

    public const string DqConsumerGroup = "im.normalizer.dq";

    public static IServiceCollection AddNormalizer(this IServiceCollection services, IConfiguration configuration)
    {
        var environmentName = configuration["DOTNET_ENVIRONMENT"]
            ?? configuration["ASPNETCORE_ENVIRONMENT"]
            ?? "Production";
        return AddNormalizer(services, configuration, environmentName);
    }

    public static IServiceCollection AddNormalizer(
        this IServiceCollection services,
        IConfiguration configuration,
        string environmentName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);

        var connectionString = configuration.GetConnectionString("Normalizer");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'Normalizer' ausente.");

        var storagePath = configuration["Normalizer:StoragePath"];
        if (string.IsNullOrWhiteSpace(storagePath))
            throw new InvalidOperationException("Normalizer:StoragePath ausente.");

        services.AddSingleton(TimeProvider.System);
        AddRegistry(services, configuration, RegistryDefaults.NelogicaProfileForEnvironment(environmentName));
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<IRawStorage>(_ => new LocalDiskRawStorage(storagePath));
        services.AddSingleton<IAliasCache, InMemoryAliasCache>();
        services.AddSingleton(provider => new InoaMapper(provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<NelogicaMapper>();
        services.AddSingleton<IdentityResolver>();
        services.AddSingleton<IdentityDecisionApplier>();
        services.AddSingleton<DqResolvedHandler>();
        services.AddSingleton<CandidateChannel>();
        AddCandidatePublisher(services, configuration);
        services.AddSingleton<NormalizerInbox>();
        services.AddSingleton(BatchRetryOptions.From(configuration.GetSection(BatchRetryOptions.Section)));
        services.AddSingleton<BatchAttempts>();
        services.AddSingleton<BatchBacklogMetrics>();
        services.AddSingleton<CandidateProcessor>();
        services.AddSingleton<NormalizerPump>();
        AddIdentityOutbox(services, configuration);
        services.AddHostedService<NormalizerDatabaseInitializer>();
        services.AddHostedService<IdentityOutboxWorker>();
        services.AddHostedService<NormalizerWorker>();
        return services;
    }

    /// <summary>
    /// Perfil do Inoa vindo do Registry (decisão 11 do design da Fase 1), injetado como
    /// <c>IRegistryConfig&lt;SourceProfile&gt;</c>. Registrado antes dos outros serviços de fundo: a carga da subida
    /// termina antes do primeiro lote. Com o candidate pelo Kafka, as versões novas chegam pelo <c>im.admin.v1</c>.
    /// </summary>
    private static void AddRegistry(
        IServiceCollection services,
        IConfiguration configuration,
        SourceProfile nelogicaProfile)
    {
        var options = RegistryClientOptions.From(configuration.GetSection(RegistrySection));
        var nelogicaItem = RegistryItems.SourceProfile(nelogicaProfile);
        if (options is null)
        {
            services
                .AddRegistryCodeDefault(RegistryItems.InoaProfile)
                .AddRegistryCodeDefault(nelogicaItem);
            return;
        }

        var kafka = TransportOf(configuration) == CandidateTransport.Kafka ? NormalizerKafka(configuration) : null;
        services
            .AddRegistryClient(options, kafka)
            .AddRegistryConfig(RegistryItems.InoaProfile)
            .AddRegistryConfig(nelogicaItem);
    }

    private static KafkaOptions NormalizerKafka(IConfiguration configuration) =>
        KafkaOptions.From(configuration.GetSection("Normalizer:Kafka"));

    /// <summary>
    /// Conflito de identidade sai pela <c>normalizer_outbox</c>. Com o candidate no Kafka, o dreno publica
    /// no <c>im.dq.v1</c>; sem Kafka, vai para o log.
    /// </summary>
    private static void AddIdentityOutbox(IServiceCollection services, IConfiguration configuration)
    {
        if (TransportOf(configuration) == CandidateTransport.Kafka)
            services.AddSingleton<IIdentityOutboxPublisher, KafkaIdentityOutboxPublisher>();
        else
            services.AddSingleton<IIdentityOutboxPublisher, LoggingIdentityOutboxPublisher>();

        services.AddSingleton<IdentityOutboxDispatcher>();
    }

    private static void AddCandidatePublisher(IServiceCollection services, IConfiguration configuration)
    {
        switch (TransportOf(configuration))
        {
            case CandidateTransport.Memory:
                services.AddSingleton<ICandidatePublisher>(provider => provider.GetRequiredService<CandidateChannel>());
                break;
            case CandidateTransport.Kafka:
                services.AddKafkaMessaging(NormalizerKafka(configuration));
                services.AddSingleton<ICandidatePublisher, KafkaCandidatePublisher>();
                services.AddKafkaConsumer<object, DqResolvedHandler>(new KafkaConsumerOptions
                {
                    Topic = Topics.Dq,
                    GroupId = DqConsumerGroup,
                });
                break;
            default:
                services.AddSingleton<ICandidatePublisher, CandidateInboxPublisher>();
                break;
        }
    }

    private static CandidateTransport TransportOf(IConfiguration configuration)
    {
        var configured = configuration["Normalizer:CandidateTransport"];
        if (string.IsNullOrWhiteSpace(configured))
            return CandidateTransport.Inbox;

        return Enum.TryParse<CandidateTransport>(configured, ignoreCase: true, out var transport)
               && Enum.IsDefined(transport)
            ? transport
            : throw new InvalidOperationException(
                $"Normalizer:CandidateTransport '{configured}' inválido. Use Inbox, Kafka ou Memory.");
    }
}
