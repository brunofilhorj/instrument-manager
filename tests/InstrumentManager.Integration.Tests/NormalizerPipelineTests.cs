using System.Text;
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
using InstrumentManager.Sources;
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

    [Fact]
    public async Task Batch_with_unknown_format_ends_in_quarantine_without_blocking_the_batches_around_it()
    {
        var clock = new ManualTime(DateTimeOffset.UtcNow);
        using var host = BuildHost(time: clock);
        using var metrics = new BacklogListener(host.Services.GetRequiredService<BatchBacklogMetrics>());
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();

        await StoreAsync(storage, dataSource, "inoa", Equity("ZZT240", "900000000240", "vendor-zzt240"), "batch-1-good");
        await StoreAsync(storage, dataSource, "inoa", "{}"u8.ToArray(), "batch-2-bad", "unknown.format");
        await StoreAsync(storage, dataSource, "inoa", Equity("ZZT241", "900000000241", "vendor-zzt241"), "batch-3-good");

        Assert.Equal(2, await pump.DrainAsync(CancellationToken.None));
        Assert.Equal(["TICKER:ZZT240", "TICKER:ZZT241"], Subjects(bus));

        // A espera dobra a cada falha e o lote não é lido antes da hora.
        foreach (var (attempts, wait) in new[] { (1, 30), (2, 60), (3, 120), (4, 240) })
        {
            var attempt = await AttemptAsync("batch-2-bad");
            Assert.Equal(attempts, attempt!.Attempts);
            Assert.Equal(TimeSpan.FromSeconds(wait), attempt.NextAttemptAt - attempt.LastAttemptAt);
            Assert.Equal((1, 0), metrics.Read());

            clock.Advance(TimeSpan.FromSeconds(wait - 1));
            await pump.DrainAsync(CancellationToken.None);
            Assert.Equal(attempts, (await AttemptAsync("batch-2-bad"))!.Attempts);

            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(0, await pump.DrainAsync(CancellationToken.None));
        }

        var quarantined = await AttemptAsync("batch-2-bad");
        Assert.Equal(5, quarantined!.Attempts);
        Assert.Null(quarantined.NextAttemptAt);
        Assert.Contains("unknown.format", quarantined.LastError);
        Assert.Equal((0, 1), metrics.Read());
        Assert.Empty(await SummariesAsync("batch-2-bad"));

        clock.Advance(TimeSpan.FromDays(1));
        await pump.DrainAsync(CancellationToken.None);
        Assert.Equal(5, (await AttemptAsync("batch-2-bad"))!.Attempts);
    }

    [Fact]
    public async Task Retry_command_returns_a_quarantined_batch_to_the_queue()
    {
        using var host = BuildHost(maxAttempts: 1);
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();
        var configuration = host.Services.GetRequiredService<IConfiguration>();

        await StoreAsync(storage, dataSource, "inoa", Equity("ZZT242", "900000000242", "vendor-zzt242"), "batch-retry", "unknown.format");
        Assert.Equal(0, await pump.DrainAsync(CancellationToken.None));
        Assert.Null((await AttemptAsync("batch-retry"))!.NextAttemptAt);

        await ExecuteAsync("UPDATE raw_batches SET format = @format WHERE batch_id = 'batch-retry'", ("format", InoaFormats.Json));
        Assert.Equal(0, await pump.DrainAsync(CancellationToken.None));

        Assert.Equal(1, await RetryCommand.ExecuteAsync(["--batch"], configuration, CancellationToken.None));
        Assert.Equal(1, await RetryCommand.ExecuteAsync(["--batch", "batch-missing"], configuration, CancellationToken.None));
        Assert.Equal(0, await RetryCommand.ExecuteAsync(["--batch", "batch-retry"], configuration, CancellationToken.None));

        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        Assert.Equal(["TICKER:ZZT242"], Subjects(bus));
        Assert.Null(await AttemptAsync("batch-retry"));
        Assert.Single(await SummariesAsync("batch-retry"));
    }

    [Fact]
    public async Task Item_with_invalid_data_is_rejected_alone_with_the_reason_in_the_summary()
    {
        using var host = BuildHost();
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();

        var payload = "["
            + string.Join(
                ",",
                EquityText("ZZT243", "900000000243", "vendor-zzt243", "ZZT243 ON"),
                EquityText("ZZT244", "900000000244", "vendor-zzt244", ""),
                EquityText("ZZT245", "900000000245", "vendor-zzt245", "BROKEN").Replace("BROKEN", "\\ud800"),
                EquityText("ZZT246", "900000000246", "vendor-zzt246", "BROKEN").Replace("BROKEN", "ZZT246\\u0000ON"),
                EquityText("ZZT247", "900000000247", "vendor-zzt247", "ZZT247 ON"))
            + "]";
        await StoreAsync(storage, dataSource, "inoa", System.Text.Encoding.UTF8.GetBytes(payload), "batch-items");

        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));

        Assert.Equal(["TICKER:ZZT243", "TICKER:ZZT247"], Subjects(bus));
        Assert.Null(await AttemptAsync("batch-items"));
        var summary = Assert.Single(await SummariesAsync("batch-items"));
        Assert.Equal(2, summary.Candidates);
        Assert.All(summary.Skipped, skipped => Assert.Equal(IngestSkipReasons.Unmapped, skipped.Reason));
        Assert.Equal(3, summary.Skipped.Sum(skipped => skipped.Count));
        var examples = summary.Skipped.SelectMany(skipped => skipped.Examples).ToArray();
        Assert.Contains("TICKER:ZZT244: Claim name ausente.", examples);
        Assert.Contains(examples, example => example.StartsWith("Erro ao mapear o item:", StringComparison.Ordinal));
        Assert.Contains(examples, example => example.StartsWith("TICKER:ZZT246:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Publisher_outage_retries_the_batch_instead_of_rejecting_its_items()
    {
        var clock = new ManualTime(DateTimeOffset.UtcNow);
        var publisher = new FlakyPublisher();
        using var host = BuildHost(time: clock, publisher: publisher);
        await PrepareAsync(host);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();

        await StoreAsync(storage, dataSource, "inoa", Equity("ZZT248", "900000000248", "vendor-zzt248"), "batch-outage");
        Assert.Equal(0, await pump.DrainAsync(CancellationToken.None));
        Assert.Equal(1, (await AttemptAsync("batch-outage"))!.Attempts);
        Assert.Empty(await SummariesAsync("batch-outage"));

        publisher.Available = true;
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        Assert.Equal(["TICKER:ZZT248"], publisher.Subjects);
        Assert.Null(await AttemptAsync("batch-outage"));
        var summary = Assert.Single(await SummariesAsync("batch-outage"));
        Assert.Equal(1, summary.Candidates);
        Assert.Empty(summary.Skipped);
    }

    [Fact]
    public async Task Profile_approved_with_the_host_running_releases_the_batches_of_a_new_source()
    {
        using var host = BuildHost(maxAttempts: 1, registry: true);
        await PrepareAsync(host);
        var catalog = host.Services.GetRequiredService<RegistryConfigCatalog>();
        await catalog.LoadAllAsync(CancellationToken.None);
        var storage = host.Services.GetRequiredService<IRawStorage>();
        var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var bus = host.Services.GetRequiredService<CandidateChannel>();

        await StoreAsync(storage, dataSource, "nova", Equity("ZZT250", "900000000250", "vendor-zzt250"), "batch-new-source");
        Assert.Equal(0, await pump.DrainAsync(CancellationToken.None));
        var attempt = await AttemptAsync("batch-new-source");
        Assert.Null(attempt!.NextAttemptAt);
        Assert.Contains("No source profile is registered for 'nova'", attempt.LastError);

        // O mesmo caminho do source.registered que chega pelo im.admin.v1.
        var approved = new SourceProfile("nova", canCreateInstruments: true, targets: [new SourceTarget([], [], SourceMode.Active)]);
        await catalog.ApplyAsync(
            RegistryItemKey.ForSourceProfile("nova"),
            new RegistryActiveVersion(1, JsonSerializer.SerializeToElement(approved, RegistryContent.Options)),
            CancellationToken.None);
        Assert.True(await host.Services.GetRequiredService<BatchAttempts>().RetryAsync("batch-new-source", CancellationToken.None));

        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        var candidate = Take(bus, "ZZT250");
        Assert.Equal("nova", candidate.Data.SourceId);
        Assert.NotNull(candidate.Data.InstrumentId);
    }

    /// <summary>Until the Normalizer handles enrichment, the batch must wait in quarantine instead of being confirmed.</summary>
    [Fact]
    public async Task Enrichment_batch_is_kept_in_quarantine()
    {
        using var host = BuildHost(maxAttempts: 1);
        await PrepareAsync(host);
        const string payload = """
            {"sourceId":"inoa","type":"analysis","schemaVersion":1,"itemKey":"A-1","operation":"Upsert","references":[],
             "observedAt":"2026-12-22T10:00:00Z","payload":{"score":1}}
            """;

        await StoreAsync(
            host.Services.GetRequiredService<IRawStorage>(),
            host.Services.GetRequiredService<NpgsqlDataSource>(),
            "inoa",
            Encoding.UTF8.GetBytes(payload),
            "batch-enrichment",
            EnrichmentFormats.Json);

        Assert.Equal(0, await host.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None));
        var attempt = await AttemptAsync("batch-enrichment");
        Assert.Null(attempt!.NextAttemptAt);
        Assert.Contains("does not process enrichment", attempt.LastError);
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private IHost BuildHost(
        SourceProfile? profile = null,
        SourceProfile? nelogicaProfile = null,
        TimeProvider? time = null,
        ICandidatePublisher? publisher = null,
        int maxAttempts = 5,
        bool registry = false)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = postgres.ConnectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = "Memory",
            ["Normalizer:Retry:MaxAttempts"] = maxAttempts.ToString(),
        });
        if (registry)
        {
            // Porta discard: a conexão é recusada na hora, como um Admin.Api fora do ar.
            builder.Configuration["Normalizer:Registry:BaseAddress"] = "http://127.0.0.1:9/";
            builder.Configuration["Normalizer:Registry:LocalCopyDirectory"] = Path.Combine(_storagePath, "registry");
        }

        builder.Services.AddNormalizer(builder.Configuration);
        if (profile is not null || nelogicaProfile is not null)
        {
            builder.Services.AddSingleton<IRegistryCollection<SourceProfile>>(
                new FixedSourceProfiles(new[] { profile, nelogicaProfile }.OfType<SourceProfile>().ToArray()));
        }

        if (time is not null)
            builder.Services.AddSingleton(time);
        if (publisher is not null)
            builder.Services.AddSingleton(publisher);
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
        await using (var attempts = new NpgsqlCommand("DELETE FROM normalizer_attempt", connection))
            await attempts.ExecuteNonQueryAsync();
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

    private static List<string> Subjects(CandidateChannel bus)
    {
        var subjects = new List<string>();
        while (bus.TryRead(out var candidate))
            subjects.Add(candidate!.Subject);

        return subjects;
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

    private static byte[] Equity(string symbol, string securityId, string vendorId) =>
        System.Text.Encoding.UTF8.GetBytes(EquityText(symbol, securityId, vendorId, symbol + " ON"));

    private static string EquityText(string symbol, string securityId, string vendorId, string description)
    {
        var node = JsonNode.Parse(File.ReadAllText(Sample("equities.json")))!.AsObject();
        node["symbol"] = symbol;
        node["securityID"] = securityId;
        node["id"] = vendorId;
        node["description"] = description;
        return node.ToJsonString();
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

    private async Task<Attempt?> AttemptAsync(string batchId)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT attempts, last_attempt_at, next_attempt_at, last_error FROM normalizer_attempt WHERE batch_id = @batch_id",
            connection);
        command.Parameters.AddWithValue("batch_id", batchId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        return new Attempt(
            reader.GetInt32(0),
            reader.GetFieldValue<DateTimeOffset>(1),
            reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2),
            reader.GetString(3));
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters) =>
        await CountAsync(sql, parameters);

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

    private sealed record Attempt(int Attempts, DateTimeOffset LastAttemptAt, DateTimeOffset? NextAttemptAt, string LastError);

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        // O PostgreSQL guarda microssegundos: sem truncar, a comparação de "na hora exata" falha por arredondamento.
        private DateTimeOffset _now = new(start.Ticks - start.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FlakyPublisher : ICandidatePublisher
    {
        public bool Available { get; set; }

        public List<string> Subjects { get; } = [];

        public Task PublishAsync(EventEnvelope<InstrumentCandidate> candidate, CancellationToken cancellationToken)
        {
            if (!Available)
                throw new InvalidOperationException("Broker unavailable.");

            Subjects.Add(candidate.Subject);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Lê as métricas como o OpenTelemetry faz na coleta, só as do host do teste: outros hosts do processo publicam
    /// os mesmos instrumentos.
    /// </summary>
    private sealed class BacklogListener : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly Dictionary<string, long> _values = [];

        public BacklogListener(BatchBacklogMetrics source)
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, source))
                    listener.EnableMeasurementEvents(instrument);
            };
            _listener.SetMeasurementEventCallback<long>((instrument, value, _, _) => _values[instrument.Name] = value);
            _listener.Start();
        }

        public (long Retrying, long Quarantined) Read()
        {
            _listener.RecordObservableInstruments();
            return (_values["normalizer.batches.retrying"], _values["normalizer.batches.quarantined"]);
        }

        public void Dispose() => _listener.Dispose();
    }
}
