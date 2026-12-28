using InstrumentManager.ApiDocs;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Master.Metrics;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.Provenance;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Messaging;
using InstrumentManager.Registry.Client;
using Npgsql;

namespace InstrumentManager.Master;

public static class MasterServiceCollectionExtensions
{
    public const string CandidateConsumerGroup = "im.master.candidate";

    public const string DqConsumerGroup = "im.master.dq";

    /// <summary>Seção do Registry no Master. Sem <c>BaseAddress</c>, valem os padrões do código, como na Fase 0.</summary>
    public const string RegistrySection = "Master:Registry";

    public static IServiceCollection AddMaster(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Master");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'Master' ausente.");

        services.AddSingleton(TimeProvider.System);
        AddRegistry(services, configuration);
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<ISurvivorshipEngine, SurvivorshipEngine>();
        services.AddSingleton<InstrumentReadProjector>();
        services.AddSingleton<InstrumentStateReader>();
        services.AddSingleton<CandidateApplier>();
        services.AddSingleton<CandidateInbox>();
        services.AddSingleton<CandidateInboxCleaner>();
        services.AddSingleton<OutboxCleaner>();
        AddOutboxPublisher(services, configuration);
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<MasterDatabaseInitializer>();
        AddCandidateTransport(services, configuration);
        services.AddHostedService<OutboxWorker>();
        services.AddHostedService<CandidateInboxRetentionWorker>();
        services.AddHostedService<OutboxRetentionWorker>();
        services.AddHostedService<CuratorshipExpiryWorker>();
        services.AddSingleton<FieldCoverageMetrics>();
        services.AddHostedService<FieldCoverageWorker>();
        AddFieldPolicyRecalculation(services);
        return services;
    }

    /// <summary>
    /// A leitura da proveniência por HTTP. Fica fora do <see cref="AddMaster"/> porque os comandos e os testes sobem
    /// o Master sem servidor web.
    /// </summary>
    public static IServiceCollection AddMasterApi(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddProblemDetails();
        services.AddInstrumentManagerApiDocs();
        services.AddInstrumentManagerAuth(configuration, environment);
        services.AddSingleton<ProvenanceStore>();
        return services;
    }

    /// <summary>
    /// Recálculo por mudança da política de campo (decisão 14): o Registry.Client avisa pelo
    /// <see cref="IRegistryConfigObserver{T}"/>, sem um segundo consumidor do <c>im.admin.v1</c>.
    /// Com o Registry desligado não há versão, e o worker não tem o que fazer.
    /// </summary>
    private static void AddFieldPolicyRecalculation(IServiceCollection services)
    {
        services.AddSingleton<FieldPolicyChangeSignal>();
        services.AddSingleton<IRegistryConfigObserver<FieldPolicySet>>(
            provider => provider.GetRequiredService<FieldPolicyChangeSignal>());
        services.AddSingleton<FieldPolicyRecalculationStore>();
        services.AddSingleton<FieldPolicyRecalculator>();
        services.AddHostedService<FieldPolicyRecalculationWorker>();
    }

    /// <summary>
    /// Política de campo e retenção vêm do Registry (decisão 11 do design da Fase 1). Registrado antes dos outros
    /// serviços de fundo: a carga da subida termina antes de o Master aplicar o primeiro candidate.
    /// Com o Kafka em uso no host, as versões novas chegam pelo <c>im.admin.v1</c>.
    /// </summary>
    private static void AddRegistry(IServiceCollection services, IConfiguration configuration)
    {
        var options = RegistryClientOptions.From(configuration.GetSection(RegistrySection));
        if (options is null)
        {
            services
                .AddRegistryCodeDefault(RegistryItems.FieldPolicySet)
                .AddRegistryCodeDefault(RegistryItems.RetentionPolicy);
            return;
        }

        services
            .AddRegistryClient(options, UsesKafka(configuration) ? MasterKafka(configuration) : null)
            .AddRegistryConfig(RegistryItems.FieldPolicySet)
            .AddRegistryConfig(RegistryItems.RetentionPolicy);
    }

    private static bool UsesKafka(IConfiguration configuration) =>
        CandidateTransportOf(configuration) == MasterCandidateTransport.Kafka
        || configuration.GetValue<bool>("Master:Kafka:Enabled");

    private static KafkaOptions MasterKafka(IConfiguration configuration) =>
        KafkaOptions.From(configuration.GetSection("Master:Kafka"));

    /// <summary>
    /// O Master lê o candidate da <c>candidate_inbox</c> (padrão) ou do Kafka, conforme <c>Master:CandidateTransport</c>.
    /// </summary>
    private static void AddCandidateTransport(IServiceCollection services, IConfiguration configuration)
    {
        if (CandidateTransportOf(configuration) == MasterCandidateTransport.Inbox)
        {
            services.AddHostedService<MasterWorker>();
            return;
        }

        services.AddKafkaMessaging(MasterKafka(configuration));
        services.AddKafkaConsumer<InstrumentCandidate, KafkaCandidateHandler>(new KafkaConsumerOptions
        {
            Topic = Topics.InstrumentCandidate,
            GroupId = CandidateConsumerGroup,
        });
        services.AddKafkaConsumer<object, DqResolvedHandler>(new KafkaConsumerOptions
        {
            Topic = Topics.Dq,
            GroupId = DqConsumerGroup,
        });
    }

    private static MasterCandidateTransport CandidateTransportOf(IConfiguration configuration)
    {
        var configured = configuration["Master:CandidateTransport"];
        if (string.IsNullOrWhiteSpace(configured))
            return MasterCandidateTransport.Inbox;

        return Enum.TryParse<MasterCandidateTransport>(configured, ignoreCase: true, out var transport)
               && Enum.IsDefined(transport)
            ? transport
            : throw new InvalidOperationException(
                $"Master:CandidateTransport '{configured}' inválido. Use Inbox ou Kafka.");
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

        services.AddKafkaMessaging(MasterKafka(configuration));
        services.AddSingleton<IOutboxPublisher, KafkaOutboxPublisher>();
        AddDqConsumer(services, configuration);
    }

    /// <summary>
    /// Com o Kafka ligado, o Master consome <c>dq.resolved</c> no <c>im.dq.v1</c>.
    /// O transporte de candidate já registra o mesmo consumidor quando o Kafka está em uso.
    /// </summary>
    private static void AddDqConsumer(IServiceCollection services, IConfiguration configuration)
    {
        if (CandidateTransportOf(configuration) == MasterCandidateTransport.Kafka)
            return;

        services.AddKafkaConsumer<object, DqResolvedHandler>(new KafkaConsumerOptions
        {
            Topic = Topics.Dq,
            GroupId = DqConsumerGroup,
        });
    }
}
