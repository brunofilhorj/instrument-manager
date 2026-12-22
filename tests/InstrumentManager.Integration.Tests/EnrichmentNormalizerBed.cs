using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>A Normalizer with a source that creates no instrument and two enrichment types, on its own database.</summary>
public abstract class EnrichmentNormalizerBed(PostgresFixture postgres) : IAsyncLifetime
{
    protected const string Source = "parceiro";
    protected const string Isin = "BRENBRACNOR2";

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-enrichment-" + Guid.NewGuid().ToString("n"));
    private string _connectionString = string.Empty;
    private IHost? _host;

    protected ManualTime Clock { get; } = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync()
    {
        _host?.Dispose();
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
        return Task.CompletedTask;
    }

    protected static SourceTarget Target(SourceMode mode) => new([], [], mode, ["analysis"]);

    protected static EnrichmentReference Reference(string refId, params (string Type, string Value)[] identifiers) =>
        new(refId, identifiers.Select(identifier => new EnrichmentIdentifier(identifier.Type, identifier.Value)).ToArray(), Required: true);

    protected static EnrichmentSubmission Item(string key, params EnrichmentReference[] references) =>
        new(
            Source,
            "analysis",
            1,
            key,
            EnrichmentOperation.Upsert,
            references,
            new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero),
            JsonSerializer.SerializeToElement(new { score = 10.5m }));

    protected async Task StartAsync(params SourceTarget[] targets)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = "Memory",
        });
        builder.Services.AddNormalizer(builder.Configuration);
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddSingleton<IRegistryCollection<SourceProfile>>(new FixedSourceProfiles(
            new SourceProfile(Source, canCreateInstruments: false, targets, aliasTypes: [IdentifierType.INTERNAL_CODE])));
        builder.Services.AddSingleton<IRegistryCollection<EnrichmentType>>(new FixedEnrichmentTypes("analysis", "other"));
        _host = builder.Build();

        await LandingSchema.ApplyAsync(_connectionString);
        await _host.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single().StartAsync(CancellationToken.None);
    }

    protected T Service<T>() where T : notnull => _host!.Services.GetRequiredService<T>();

    protected async Task<Guid> RegisterAsync(string ticker, string securityId, string? isin = Isin)
    {
        var decision = await Service<IdentityResolver>().ResolveAsync(new IdentityRequest(
            InstrumentKind.Equity, ticker, "BRL", null, isin, null, null, null,
            [
                new NormalizedIdentifier(IdentifierType.TICKER, ticker, null, null, null, null),
                new NormalizedIdentifier(IdentifierType.B3_SECURITY_ID, securityId, null, null, null, null),
            ]));
        return Assert.IsType<IdentityDecision.Resolved>(decision).InstrumentId;
    }

    protected async Task NormalizeAsync(string batchId, params EnrichmentSubmission[] items)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes(
            $"[{string.Join(',', items.Select(item => System.Text.Encoding.UTF8.GetString(EnrichmentFormats.Write(item))))}]");
        await NormalizeRawAsync(Source, EnrichmentFormats.Json, batchId, payload);
    }

    protected async Task NormalizeRawAsync(string sourceId, string format, string batchId, byte[] payload)
    {
        var stored = await Service<IRawStorage>().PutAsync(payload, CancellationToken.None);
        await new RawBatchStore(Service<NpgsqlDataSource>()).SaveAsync(
            new RawBatch(batchId, sourceId, format, stored.Hash, stored.ObjectUri, stored.Size, DateTimeOffset.UtcNow),
            CancellationToken.None);
        Assert.Equal(1, await Service<NormalizerPump>().DrainAsync(CancellationToken.None));
    }

    /// <summary>The curation events queued, in order.</summary>
    protected async Task<IReadOnlyList<(string Type, JsonElement Payload)>> DqAsync()
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(
            "SELECT type, payload::text FROM normalizer_outbox WHERE type LIKE 'dq.%' ORDER BY occurred_at, event_id");
        await using var reader = await command.ExecuteReaderAsync();
        var events = new List<(string, JsonElement)>();
        while (await reader.ReadAsync())
            events.Add((reader.GetString(0), JsonSerializer.Deserialize<JsonElement>(reader.GetString(1))));
        return events;
    }

    protected async Task<IReadOnlyList<(string Subject, EnrichmentReceived Item)>> ReceivedAsync()
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(
            $"SELECT subject, payload::text FROM normalizer_outbox WHERE type = '{EventTypes.EnrichmentReceived}'");
        await using var reader = await command.ExecuteReaderAsync();
        var received = new List<(string, EnrichmentReceived)>();
        while (await reader.ReadAsync())
            received.Add((reader.GetString(0), JsonSerializer.Deserialize<EnrichmentReceived>(reader.GetString(1))!));
        return received;
    }

    protected async Task<IngestBatchNormalized> SummaryAsync(string batchId) =>
        JsonSerializer.Deserialize<IngestBatchNormalized>(await ScalarAsync<string>(
            $"SELECT payload::text FROM normalizer_outbox WHERE type = '{EventTypes.IngestBatchNormalized}' AND correlation_id = '{batchId}'"))!;

    protected async Task<string> SkipReasonAsync(string batchId) => Assert.Single((await SummaryAsync(batchId)).Skipped).Reason;

    protected async Task<(int Candidates, int EnrichmentItems)> PublishedAsync(string batchId)
    {
        var summary = await SummaryAsync(batchId);
        Assert.Empty(summary.Skipped);
        return (summary.Candidates, summary.EnrichmentItems);
    }

    protected async Task<T> ScalarAsync<T>(string sql)
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(sql);
        return Assert.IsType<T>(await command.ExecuteScalarAsync());
    }

    protected async Task ExecuteAsync(string sql)
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
