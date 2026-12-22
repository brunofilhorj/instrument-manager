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

/// <summary>Enrichment items from a stored batch to the <c>normalizer_outbox</c>, with a source that creates no instrument.</summary>
[Collection(PostgresCollection.Name)]
public sealed class EnrichmentNormalizationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Source = "parceiro";
    private const string Isin = "BRENBRACNOR2";

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-enrichment-" + Guid.NewGuid().ToString("n"));
    private string _connectionString = string.Empty;
    private IHost? _host;

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync()
    {
        _host?.Dispose();
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
        return Task.CompletedTask;
    }

    /// <summary>Criterion 3.5: a ticker and the content are enough.</summary>
    [Fact]
    public async Task Item_with_only_a_ticker_goes_on_with_the_instrument_and_its_kind()
    {
        await StartAsync(Target(SourceMode.Active));
        var enbr3 = await RegisterAsync("ENBR3", "A");

        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "enbr3"))) with { Type = "ANALYSIS" });

        var (subject, received) = Assert.Single(await ReceivedAsync());
        Assert.Equal("parceiro:analysis:A-1", subject);
        Assert.Equal((Source, "analysis", "Active"), (received.SourceId, received.Type, received.Mode));
        Assert.Equal(new ResolvedReference("main", true, enbr3.ToString(), "Equity"), Assert.Single(received.References));
        Assert.Equal(10.5m, received.Payload.GetProperty("score").GetDecimal());
        Assert.Equal((0, 1), await PublishedAsync("b1"));
    }

    [Fact]
    public async Task Batch_that_runs_again_does_not_queue_the_items_twice()
    {
        await StartAsync(Target(SourceMode.Shadow));
        await RegisterAsync("ENBR3", "A");
        var item = Item("A-1", Reference("main", ("TICKER", "ENBR3")));

        await NormalizeAsync("b1", item, item);
        await ExecuteAsync("DELETE FROM normalizer_processed");
        Assert.Equal(1, await Service<NormalizerPump>().DrainAsync(CancellationToken.None));

        // The same key twice in one batch is two items, as in a series.
        Assert.Equal(["Shadow", "Shadow"], (await ReceivedAsync()).Select(entry => entry.Item.Mode));
    }

    [Fact]
    public async Task Shared_isin_without_a_ticker_goes_to_quarantine()
    {
        await StartAsync(Target(SourceMode.Active));
        await RegisterAsync("ENBR3", "A");
        await RegisterAsync("ENBR3F", "B");

        await NormalizeAsync("b1", Item("A-1", Reference("main", ("ISIN", Isin))));

        Assert.Empty(await ReceivedAsync());
        Assert.Equal(IngestSkipReasons.Quarantined, await SkipReasonAsync("b1"));
        Assert.Contains("analysis A-1 (main)", await ScalarAsync<string>("SELECT reason FROM quarantine"));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM normalizer_outbox WHERE type = '{EventTypes.DqConflictDetected}'"));
    }

    [Fact]
    public async Task Item_without_a_released_type_is_skipped_with_the_reason()
    {
        await StartAsync(
            new SourceTarget([], [], SourceMode.Active),
            new SourceTarget([InstrumentKind.Equity], [], SourceMode.Off, ["analysis"]),
            new SourceTarget([], [], SourceMode.Off, ["other"]),
            new SourceTarget([InstrumentKind.FII], [], SourceMode.Active, ["analysis"]));
        await RegisterAsync("ENBR3", "A");
        var reference = Reference("main", ("TICKER", "ENBR3"), ("INTERNAL_CODE", "X-1"));

        await NormalizeAsync("no-target", Item("A-1", reference) with { Type = "other" });
        await NormalizeAsync("off-for-the-kind", Item("A-1", reference));
        await NormalizeAsync("unregistered", Item("A-1", reference) with { Type = "unknown" });

        Assert.Empty(await ReceivedAsync());
        Assert.Equal(IngestSkipReasons.ScopeOff, await SkipReasonAsync("no-target"));
        Assert.Equal(IngestSkipReasons.ScopeOff, await SkipReasonAsync("off-for-the-kind"));
        Assert.Equal(IngestSkipReasons.UnregisteredType, await SkipReasonAsync("unregistered"));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM instrument_aliases WHERE id_type = 'INTERNAL_CODE'"));
    }

    [Fact]
    public async Task Missing_instrument_holds_a_required_reference_only_and_creates_nothing()
    {
        await StartAsync(Target(SourceMode.Active));
        var enbr3 = await RegisterAsync("ENBR3", "A");
        var found = Reference("found", ("TICKER", "ENBR3"));
        var missing = Reference("missing", ("TICKER", "ZZZZ3"));

        await NormalizeAsync(
            "b1",
            Item("required", found, missing),
            Item("optional", found, missing with { Required = false }),
            Item("none"));

        var received = (await ReceivedAsync()).Select(entry => entry.Item).ToDictionary(item => item.ItemKey);
        Assert.Equal(["none", "optional"], received.Keys.Order());
        Assert.Equal(
            [new ResolvedReference("found", true, enbr3.ToString(), "Equity"), new ResolvedReference("missing", false, null, null)],
            received["optional"].References);
        Assert.Empty(received["none"].References);
        Assert.Equal(IngestSkipReasons.PendingReference, await SkipReasonAsync("b1"));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM instrument"));
    }

    [Fact]
    public async Task Reference_adds_only_the_aliases_the_profile_allows()
    {
        await StartAsync(Target(SourceMode.Active));
        await RegisterAsync("ENBR3", "A");

        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3"), ("INTERNAL_CODE", "X-1"), ("BBG_TICKER", "ENBR3 BZ"))));

        Assert.Single(await ReceivedAsync());
        Assert.Equal(
            "INTERNAL_CODE:X-1:parceiro",
            await ScalarAsync<string>(
                $"SELECT string_agg(id_type || ':' || id_value || ':' || source_system, ',') FROM instrument_aliases WHERE source_system = '{Source}'"));
    }

    [Fact]
    public async Task Content_the_database_refuses_only_drops_its_item()
    {
        await StartAsync(Target(SourceMode.Active));

        await NormalizeAsync("b1", Item("bad") with { Payload = JsonSerializer.SerializeToElement(new { text = "a\0b" }) }, Item("good"));

        Assert.Equal("good", Assert.Single(await ReceivedAsync()).Item.ItemKey);
        Assert.Equal(IngestSkipReasons.Unmapped, await SkipReasonAsync("b1"));
    }

    private static SourceTarget Target(SourceMode mode) => new([], [], mode, ["analysis"]);

    private static EnrichmentReference Reference(string refId, params (string Type, string Value)[] identifiers) =>
        new(refId, identifiers.Select(identifier => new EnrichmentIdentifier(identifier.Type, identifier.Value)).ToArray(), Required: true);

    private static EnrichmentSubmission Item(string key, params EnrichmentReference[] references) =>
        new(
            Source,
            "analysis",
            1,
            key,
            EnrichmentOperation.Upsert,
            references,
            new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero),
            JsonSerializer.SerializeToElement(new { score = 10.5m }));

    private async Task StartAsync(params SourceTarget[] targets)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = "Memory",
        });
        builder.Services.AddNormalizer(builder.Configuration);
        builder.Services.AddSingleton<IRegistryCollection<SourceProfile>>(new FixedSourceProfiles(
            new SourceProfile(Source, canCreateInstruments: false, targets, aliasTypes: [IdentifierType.INTERNAL_CODE])));
        builder.Services.AddSingleton<IRegistryCollection<EnrichmentType>>(new FixedEnrichmentTypes("analysis", "other"));
        _host = builder.Build();

        await LandingSchema.ApplyAsync(_connectionString);
        await _host.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single().StartAsync(CancellationToken.None);
    }

    private T Service<T>() where T : notnull => _host!.Services.GetRequiredService<T>();

    private async Task<Guid> RegisterAsync(string ticker, string securityId)
    {
        var decision = await Service<IdentityResolver>().ResolveAsync(new IdentityRequest(
            InstrumentKind.Equity, ticker, "BRL", null, Isin, null, null, null,
            [
                new NormalizedIdentifier(IdentifierType.TICKER, ticker, null, null, null, null),
                new NormalizedIdentifier(IdentifierType.B3_SECURITY_ID, securityId, null, null, null, null),
            ]));
        return Assert.IsType<IdentityDecision.Resolved>(decision).InstrumentId;
    }

    private async Task NormalizeAsync(string batchId, params EnrichmentSubmission[] items)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes(
            $"[{string.Join(',', items.Select(item => System.Text.Encoding.UTF8.GetString(EnrichmentFormats.Write(item))))}]");
        var stored = await Service<IRawStorage>().PutAsync(payload, CancellationToken.None);
        await new RawBatchStore(Service<NpgsqlDataSource>()).SaveAsync(
            new RawBatch(batchId, Source, EnrichmentFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, DateTimeOffset.UtcNow),
            CancellationToken.None);
        Assert.Equal(1, await Service<NormalizerPump>().DrainAsync(CancellationToken.None));
    }

    private async Task<IReadOnlyList<(string Subject, EnrichmentReceived Item)>> ReceivedAsync()
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(
            $"SELECT subject, payload::text FROM normalizer_outbox WHERE type = '{EventTypes.EnrichmentReceived}'");
        await using var reader = await command.ExecuteReaderAsync();
        var received = new List<(string, EnrichmentReceived)>();
        while (await reader.ReadAsync())
            received.Add((reader.GetString(0), JsonSerializer.Deserialize<EnrichmentReceived>(reader.GetString(1))!));
        return received;
    }

    private async Task<IngestBatchNormalized> SummaryAsync(string batchId) =>
        JsonSerializer.Deserialize<IngestBatchNormalized>(await ScalarAsync<string>(
            $"SELECT payload::text FROM normalizer_outbox WHERE type = '{EventTypes.IngestBatchNormalized}' AND correlation_id = '{batchId}'"))!;

    private async Task<string> SkipReasonAsync(string batchId) => Assert.Single((await SummaryAsync(batchId)).Skipped).Reason;

    private async Task<(int Candidates, int EnrichmentItems)> PublishedAsync(string batchId)
    {
        var summary = await SummaryAsync(batchId);
        Assert.Empty(summary.Skipped);
        return (summary.Candidates, summary.EnrichmentItems);
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(sql);
        return Assert.IsType<T>(await command.ExecuteScalarAsync());
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = Service<NpgsqlDataSource>().CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
