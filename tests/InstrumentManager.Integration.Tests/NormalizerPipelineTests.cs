using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.Json.Nodes;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Sources.Nelogica;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class NormalizerPipelineTests(PostgresFixture postgres) : IDisposable
{
    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-normalizer-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public async Task Equity_sample_publishes_a_candidate_with_instrument_id_and_replay_does_not_duplicate()
    {
        using var host = BuildHost();
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var processor = host.Services.GetRequiredService<CandidateProcessor>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();

        var batch = await StoreAsync(storage, dataSource, "inoa", Equity("ZZT213", "900000000213", "vendor-zzt213"), "batch-zzt213");
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));

        var candidate = Take(bus, "ZZT213");
        Assert.Equal(EventTypes.InstrumentCandidate, candidate.Type);
        Assert.Equal("TICKER:ZZT213", candidate.Subject);
        Assert.Equal(batch.BatchId, candidate.CorrelationId);
        Assert.Equal(1d, candidate.Data.MatchScore);
        var instrumentId = Guid.Parse(candidate.Data.InstrumentId!);
        Assert.Equal("ZZT213", Claim(candidate, "identifiers.TICKER"));
        Assert.Contains(candidate.Data.Identifiers, identifier => identifier.IdType == "TICKER" && identifier.IdValue == "ZZT213");
        Assert.Equal(1, await CountAliasesAsync("ZZT213"));

        var replay = await processor.HandleAsync(batch, CancellationToken.None);
        Assert.Equal(instrumentId.ToString(), replay.Candidates[0].Data.InstrumentId);
        Assert.Equal(1, await CountAliasesAsync("ZZT213"));
        Assert.Equal(0, await pump.DrainAsync(CancellationToken.None));

        var summary = Assert.Single(await SummariesAsync(batch.BatchId));
        Assert.Equal(1, summary.Candidates);
        Assert.Empty(summary.Skipped);
    }

    [Fact]
    public async Task Out_of_scope_fund_is_consumed_without_a_candidate()
    {
        using var host = BuildHost();
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();

        await StoreAsync(storage, dataSource, "inoa", await File.ReadAllBytesAsync(Sample("funds.json")), "batch-fund");
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        Assert.False(bus.TryRead(out _));
        Assert.Equal(0, await CountAliasesAsync("11222333000144"));
        Assert.Equal(0, await pump.DrainAsync(CancellationToken.None));

        var summary = Assert.Single(await SummariesAsync("batch-fund"));
        Assert.Equal(0, summary.Candidates);
        var skipped = Assert.Single(summary.Skipped);
        Assert.Equal(IngestSkipReasons.ScopeOff, skipped.Reason);
        Assert.Equal("Fund", skipped.Kind);
        Assert.True(skipped.Count > 0);
        Assert.NotEmpty(skipped.Examples);
    }

    [Fact]
    public async Task Item_with_every_claim_off_goes_into_the_batch_summary_once()
    {
        var profile = new SourceProfile("inoa", canCreateInstruments: true, targets: [new SourceTarget([], [], SourceMode.Off)]);
        using var host = BuildHost(profile);
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var inbox = host.Services.GetRequiredService<NormalizerInbox>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();

        var batch = await StoreAsync(storage, dataSource, "inoa", Equity("ZZT230", "900000000230", "vendor-zzt230"), "batch-zzt230");
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        Assert.False(bus.TryRead(out _));

        var summary = Assert.Single(await SummariesAsync(batch.BatchId));
        Assert.Equal("inoa", summary.SourceId);
        Assert.Equal(0, summary.Candidates);
        Assert.Null(summary.ProfileVersion);
        var skipped = Assert.Single(summary.Skipped);
        Assert.Equal(IngestSkipReasons.ScopeOff, skipped.Reason);
        Assert.Equal("Equity", skipped.Kind);
        Assert.Equal(1, skipped.Count);
        Assert.Equal(["TICKER:ZZT230"], skipped.Examples);

        // Um segundo ack do mesmo lote (retentativa) não repete o resumo.
        await inbox.AcknowledgeAsync(batch, summary, CancellationToken.None);
        Assert.Single(await SummariesAsync(batch.BatchId));
    }

    [Fact]
    public async Task Source_profile_discards_off_claims_marks_shadow_claims_and_records_metric()
    {
        var profile = new SourceProfile(
            "inoa",
            canCreateInstruments: false,
            targets:
            [
                new SourceTarget([], [], SourceMode.Shadow),
                new SourceTarget([], ["name"], SourceMode.Off),
            ]);
        long discardedClaims = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "InstrumentManager.Normalizer")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "normalizer.scope.claims.discarded")
                discardedClaims += measurement;
        });
        listener.Start();

        using var host = BuildHost(profile);
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();

        await StoreAsync(storage, dataSource, "inoa", Equity("ZZT220", "900000000220", "vendor-zzt220"), "batch-zzt220");
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));

        var candidate = Take(bus, "ZZT220");
        Assert.Null(candidate.Data.InstrumentId);
        Assert.DoesNotContain(candidate.Data.Claims, claim => claim.Path == "name");
        Assert.All(candidate.Data.Claims, claim => Assert.Equal("Shadow", claim.Mode));
        Assert.Equal(1, discardedClaims);
    }

    [Fact]
    public async Task Price_source_publishes_a_pending_candidate_without_instrument_id()
    {
        using var host = BuildHost(nelogicaProfile: RegistryDefaults.NelogicaProfileForEnvironment("Local"));
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();
        var pendingBefore = await CountAsync("SELECT count(*) FROM pending_references WHERE source_system = 'nelogica'");

        await StoreAsync(
            storage,
            dataSource,
            "nelogica",
            File.ReadAllBytes(NelogicaSample("ticker-not-in-cadastro.json")),
            "batch-zzt219",
            NelogicaFormats.Json);
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));

        var candidate = Take(bus, "NLGX3");
        Assert.Null(candidate.Data.InstrumentId);
        Assert.Equal(0d, candidate.Data.MatchScore);
        Assert.Equal("nelogica", candidate.Data.SourceId);
        Assert.NotEmpty(candidate.Data.Claims);
        Assert.All(candidate.Data.Claims, claim => Assert.Equal("Shadow", claim.Mode));
        Assert.Equal(pendingBefore + 1, await CountAsync("SELECT count(*) FROM pending_references WHERE source_system = 'nelogica'"));
        Assert.Equal(0, await CountAliasesAsync("NLGX3"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private IHost BuildHost(SourceProfile? profile = null, SourceProfile? nelogicaProfile = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = postgres.ConnectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = "Memory",
        });
        builder.Services.AddNormalizer(builder.Configuration);
        if (profile is not null)
            builder.Services.AddKeyedSingleton<IRegistryConfig<SourceProfile>>("inoa", new StaticRegistryConfig(profile));
        if (nelogicaProfile is not null)
            builder.Services.AddKeyedSingleton<IRegistryConfig<SourceProfile>>(
                "nelogica",
                new StaticRegistryConfig(nelogicaProfile));
        return builder.Build();
    }

    private async Task PrepareAsync(IHost host)
    {
        await LandingSchema.ApplyAsync(postgres.ConnectionString);
        var initializer = host.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single();
        await initializer.StartAsync(CancellationToken.None);

        // A inbox lê raw_batches inteira. Limpa lotes de outros testes deste banco compartilhado.
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using (var processed = new NpgsqlCommand("DELETE FROM normalizer_processed", connection))
            await processed.ExecuteNonQueryAsync();
        await using (var summaries = new NpgsqlCommand($"DELETE FROM normalizer_outbox WHERE type = '{EventTypes.IngestBatchNormalized}'", connection))
            await summaries.ExecuteNonQueryAsync();
        await using var batches = new NpgsqlCommand("DELETE FROM raw_batches", connection);
        await batches.ExecuteNonQueryAsync();
    }

    private static async Task<StoredBatch> StoreAsync(
        IRawStorage storage,
        NpgsqlDataSource dataSource,
        string sourceId,
        byte[] payload,
        string batchId,
        string format = InoaFormats.Json)
    {
        var stored = await storage.PutAsync(payload, CancellationToken.None);
        var batch = new RawBatch(
            batchId,
            sourceId,
            format,
            stored.Hash,
            stored.ObjectUri,
            stored.Size,
            DateTimeOffset.UtcNow);
        var saved = await new RawBatchStore(dataSource).SaveAsync(batch, CancellationToken.None);
        return new StoredBatch(saved.BatchId, saved.SourceId, saved.Format, saved.Hash, saved.ObjectUri, saved.Size, saved.RecordedAt);
    }

    private static EventEnvelope<InstrumentCandidate> Take(CandidateChannel bus, string ticker)
    {
        EventEnvelope<InstrumentCandidate>? found = null;
        while (bus.TryRead(out var candidate))
        {
            if (candidate!.Data.Identifiers.Any(identifier => identifier.IdType == "TICKER" && identifier.IdValue == ticker))
                found = candidate;
        }

        return found ?? throw new InvalidOperationException($"Candidate de {ticker} não foi publicado.");
    }

    private static string? Claim(EventEnvelope<InstrumentCandidate> candidate, string path) =>
        candidate.Data.Claims.Single(claim => claim.Path == path).Value.GetString();

    private static byte[] Equity(string symbol, string securityId, string vendorId)
    {
        var node = JsonNode.Parse(File.ReadAllText(Sample("equities.json")))!.AsObject();
        node["symbol"] = symbol;
        node["securityID"] = securityId;
        node["id"] = vendorId;
        node["description"] = symbol + " ON";
        return JsonSerializer.SerializeToUtf8Bytes(node);
    }

    private async Task<IReadOnlyList<IngestBatchNormalized>> SummariesAsync(string batchId)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT subject, payload::text FROM normalizer_outbox WHERE type = @type AND correlation_id = @batch_id",
            connection);
        command.Parameters.AddWithValue("type", EventTypes.IngestBatchNormalized);
        command.Parameters.AddWithValue("batch_id", batchId);
        var summaries = new List<IngestBatchNormalized>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            Assert.Equal("inoa:" + batchId, reader.GetString(0));
            summaries.Add(JsonSerializer.Deserialize<IngestBatchNormalized>(reader.GetString(1))!);
        }

        return summaries;
    }

    private async Task<long> CountAliasesAsync(string value) =>
        await CountAsync(
            "SELECT count(*) FROM instrument_aliases WHERE id_type = 'TICKER' AND id_value = @value AND valid_to IS NULL",
            ("value", value));

    private async Task<long> CountAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static string Sample(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Amostra {fileName} não encontrada a partir de {AppContext.BaseDirectory}.");
    }

    private static string NelogicaSample(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "tests", "fixtures", "nelogica", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Fixture {fileName} was not found from {AppContext.BaseDirectory}.");
    }

    private sealed class StaticRegistryConfig(SourceProfile current) : IRegistryConfig<SourceProfile>
    {
        public SourceProfile Current { get; } = current;

        public RegistryConfigOrigin Origin => RegistryConfigOrigin.CodeDefault;

        public int? Version => null;
    }
}
