using InstrumentManager.Landing.Persistence;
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
/// Normalizer e Master em hosts separados, com a outbox do Master no Kafka. Os workers não sobem:
/// o teste drena cada etapa e vê o resultado de uma por vez.
/// </summary>
internal sealed class PipelineHosts : IDisposable
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 16, 15, 0, 0, TimeSpan.Zero);

    private readonly string _connectionString;
    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-pipeline-" + Guid.NewGuid().ToString("n"));

    public PipelineHosts(string connectionString, KafkaOptions kafka)
    {
        _connectionString = connectionString;
        Normalizer = BuildNormalizer();
        Master = BuildMaster(kafka);
    }

    public IHost Normalizer { get; }

    public IHost Master { get; }

    public async Task InitializeAsync()
    {
        await LandingSchema.ApplyAsync(_connectionString);
        await StartAsync<NormalizerDatabaseInitializer>(Normalizer);
        await StartAsync<MasterDatabaseInitializer>(Master);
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

    /// <summary>Landing → Normalizer → candidate_inbox → Master → outbox → Kafka.</summary>
    public async Task RunAsync()
    {
        await Normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None);
        await Master.Services.GetRequiredService<CandidateInbox>().DrainAsync(CancellationToken.None);
        await Master.Services.GetRequiredService<OutboxDispatcher>().DrainAsync(CancellationToken.None);
    }

    public void Dispose()
    {
        Normalizer.Dispose();
        Master.Dispose();
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private IHost BuildNormalizer()
    {
        var builder = CreateBuilder(new()
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = nameof(CandidateTransport.Inbox),
        });
        builder.Services.AddNormalizer(builder.Configuration);
        return builder.Build();
    }

    private IHost BuildMaster(KafkaOptions kafka)
    {
        var builder = CreateBuilder(new()
        {
            ["ConnectionStrings:Master"] = _connectionString,
            ["Master:StoragePath"] = _storagePath,
            ["Master:Kafka:Enabled"] = "true",
            ["Master:Kafka:BootstrapServers"] = kafka.BootstrapServers,
            ["Master:Kafka:SchemaRegistryUrl"] = kafka.SchemaRegistryUrl,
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
