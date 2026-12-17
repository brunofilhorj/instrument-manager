using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Messaging;
using Npgsql;

namespace InstrumentManager.Master;

public static class MasterServiceCollectionExtensions
{
    public const string CandidateConsumerGroup = "im.master.candidate";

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
        services.AddSingleton<InstrumentStateReader>();
        services.AddSingleton<CandidateApplier>();
        services.AddSingleton<CandidateInbox>();
        services.AddSingleton(CandidateInboxRetention.From(configuration));
        services.AddSingleton<CandidateInboxCleaner>();
        AddOutboxPublisher(services, configuration);
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<MasterDatabaseInitializer>();
        AddCandidateTransport(services, configuration);
        services.AddHostedService<OutboxWorker>();
        services.AddHostedService<CandidateInboxRetentionWorker>();
        return services;
    }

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

        services.AddKafkaMessaging(KafkaOptions.From(configuration.GetSection("Master:Kafka")));
        services.AddKafkaConsumer<InstrumentCandidate, KafkaCandidateHandler>(new KafkaConsumerOptions
        {
            Topic = Topics.InstrumentCandidate,
            GroupId = CandidateConsumerGroup,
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

        services.AddKafkaMessaging(KafkaOptions.From(configuration.GetSection("Master:Kafka")));
        services.AddSingleton<IOutboxPublisher, KafkaOutboxPublisher>();
    }
}
