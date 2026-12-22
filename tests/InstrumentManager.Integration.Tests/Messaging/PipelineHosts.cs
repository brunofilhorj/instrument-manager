using InstrumentManager.Sources;
using InstrumentManager.Contracts;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Normalizer e Master em hosts separados, com a outbox do Master no Kafka e o candidate pelo transporte escolhido.
/// Só o consumidor Kafka do candidate sobe como serviço; o resto o teste drena etapa por etapa.
/// </summary>
internal sealed class PipelineHosts : IAsyncDisposable
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 16, 15, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly string _connectionString;
    private readonly KafkaOptions _kafka;
    private readonly CandidateTransport _transport;
    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-pipeline-" + Guid.NewGuid().ToString("n"));

    public PipelineHosts(string connectionString, KafkaOptions kafka, CandidateTransport transport)
    {
        _connectionString = connectionString;
        _kafka = kafka;
        _transport = transport;
        Normalizer = BuildNormalizer();
        Master = BuildMaster();
    }

    public IHost Normalizer { get; }

    public IHost Master { get; }

    private IHostedService? CandidateConsumer =>
        Master.Services.GetServices<IHostedService>().OfType<KafkaConsumerHost<InstrumentCandidate>>().SingleOrDefault();

    public async Task InitializeAsync()
    {
        await LandingSchema.ApplyAsync(_connectionString);
        await StartAsync<NormalizerDatabaseInitializer>(Normalizer);
        await StartAsync<MasterDatabaseInitializer>(Master);
        if (CandidateConsumer is { } consumer)
            await consumer.StartAsync(CancellationToken.None);
    }

    public async Task LandAsync(string batchId, string sourceId, string fileName)
    {
        var payload = await File.ReadAllBytesAsync(InoaSamples.PathOf(fileName));
        var stored = await new LocalDiskRawStorage(_storagePath).PutAsync(payload, CancellationToken.None);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, sourceId, InoaFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, RecordedAt),
            CancellationToken.None);
    }

    /// <summary>
    /// Grava o lote pelo <see cref="LandingProcessor"/>, como o host do Landing faz com o <c>raw.received</c>.
    /// </summary>
    public async Task LandThroughLandingAsync(string batchId, string sourceId, string fileName)
    {
        var payload = await File.ReadAllBytesAsync(InoaSamples.PathOf(fileName));
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        var processor = new LandingProcessor(
            new LocalDiskRawStorage(_storagePath),
            new RawBatchStore(dataSource),
            new RawStoredChannel(),
            MapperRegistry.Discover(),
            TimeProvider.System);
        await processor.StoreAsync(
            new EventEnvelope<RawReceived>(
                Guid.CreateVersion7().ToString(),
                EventTypes.RawReceived,
                1,
                $"{sourceId}:{batchId}",
                RecordedAt,
                null,
                null,
                new RawReceived(sourceId, batchId, InoaFormats.Json, ContentHash.Sha256Hex(payload), payload, null)),
            CancellationToken.None);
    }

    /// <summary>
    /// Landing → Normalizer → candidate (inbox ou Kafka) → Master → outbox → Kafka.
    /// </summary>
    public async Task RunAsync()
    {
        await ApplyAsync();
        await DispatchOutboxAsync();
    }

    /// <summary>
    /// Landing → Normalizer → candidate → Master, sem publicar a outbox.
    /// </summary>
    public async Task ApplyAsync()
    {
        await Normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None);
        await ApplyCandidatesAsync();
    }

    public Task DispatchOutboxAsync() =>
        Master.Services.GetRequiredService<OutboxDispatcher>().DrainAsync(CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        if (CandidateConsumer is { } consumer)
            await consumer.StopAsync(CancellationToken.None);
        Normalizer.Dispose();
        Master.Dispose();
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private Task ApplyCandidatesAsync() => _transport == CandidateTransport.Kafka
        ? ConsumerGroupLag.WaitUntilCaughtUpAsync(
            _kafka.BootstrapServers,
            MasterServiceCollectionExtensions.CandidateConsumerGroup,
            Topics.InstrumentCandidate,
            Timeout)
        : Master.Services.GetRequiredService<CandidateInbox>().DrainAsync(CancellationToken.None);

    private IHost BuildNormalizer()
    {
        var builder = CreateBuilder(new()
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = _transport.ToString(),
            ["Normalizer:Kafka:BootstrapServers"] = _kafka.BootstrapServers,
            ["Normalizer:Kafka:SchemaRegistryUrl"] = _kafka.SchemaRegistryUrl,
        });
        builder.Services.AddNormalizer(builder.Configuration);
        return builder.Build();
    }

    private IHost BuildMaster()
    {
        var builder = CreateBuilder(new()
        {
            ["ConnectionStrings:Master"] = _connectionString,
            ["Master:StoragePath"] = _storagePath,
            ["Master:CandidateTransport"] = _transport.ToString(),
            ["Master:Kafka:Enabled"] = "true",
            ["Master:Kafka:BootstrapServers"] = _kafka.BootstrapServers,
            ["Master:Kafka:SchemaRegistryUrl"] = _kafka.SchemaRegistryUrl,
        });
        builder.Services.AddMaster(builder.Configuration);
        return builder.Build();
    }

    private static HostApplicationBuilder CreateBuilder(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(settings);
        return builder;
    }

    private static Task StartAsync<TInitializer>(IHost host)
        where TInitializer : IHostedService =>
        host.Services.GetServices<IHostedService>().OfType<TInitializer>().Single().StartAsync(CancellationToken.None);
}
