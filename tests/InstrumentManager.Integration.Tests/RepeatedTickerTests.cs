using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InstrumentManager.Contracts;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Persistence;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// The samples bring six active lines of PETR4 and two of IDKAETF11. Each ticker is one instrument, described by its
/// current line. The batches go from the Landing to the Query API.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class RepeatedTickerTests(PostgresFixture postgres) : IAsyncLifetime, IDisposable
{
    private const string Current = "200000176359";
    private const string Previous = "200000173535";
    private const string CitedByOptions = "200002678211";

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-lines-" + Guid.NewGuid().ToString("n"));
    private DateTimeOffset _recordedAt = new(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);
    private string _connectionString = string.Empty;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        using var normalizer = BuildNormalizer();
        await PrepareSchemasAsync(normalizer);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Six_lines_of_petr4_become_one_instrument_described_by_the_current_one(bool reversed)
    {
        var lines = Petr4();
        if (reversed)
            lines.Reverse();

        var candidates = await IngestAsync("b1", lines);

        Assert.Equal(1, candidates);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(6, await CountAsync("SELECT count(*) FROM instrument_aliases WHERE id_type = 'B3_SECURITY_ID'"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM quarantine"));

        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();
        var byTicker = await ViewAsync(client, "TICKER", "PETR4");
        Assert.Contains("PETROBRAS PN", byTicker, StringComparison.Ordinal);
        Assert.Contains("2026-05-18", byTicker, StringComparison.Ordinal);
        Assert.Equal(Current, await ResolvedAsync("identifiers.B3_SECURITY_ID"));
        // The options of the sample cite an old security id.
        Assert.Equal(byTicker, await ViewAsync(client, "B3_SECURITY_ID", CitedByOptions));
        Assert.Contains(
            $"{IngestSkipReasons.SupersededLine}",
            await TextAsync("SELECT payload::text FROM normalizer_outbox WHERE type = 'ingest.batch-normalized'"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Security_id_is_valid_since_the_line_started_trading()
    {
        await IngestAsync("b1", Petr4());

        Assert.Equal("2026-05-18", await TextAsync($"SELECT valid_from::text FROM instrument_aliases WHERE id_value = '{Current}'"));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument_aliases WHERE id_type = 'TICKER' AND valid_from IS NULL"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Etf_joined_by_the_cetip_code_is_described_by_the_current_line(bool reversed)
    {
        var lines = Sample("debts.json", "IDKAETF11");
        if (reversed)
            lines.Reverse();

        Assert.Equal(1, await IngestAsync("b1", lines));

        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal("100000162844", await ResolvedAsync("identifiers.B3_SECURITY_ID"));
        Assert.Equal("MMXXXX", await ResolvedAsync("cfiCode"));
    }

    [Fact]
    public async Task Later_batch_with_only_an_old_line_does_not_touch_the_record()
    {
        await IngestAsync("b1", [Petr4(Current)]);

        Assert.Equal(0, await IngestAsync("b2", [Petr4(Previous)]));

        Assert.Equal(Current, await ResolvedAsync("identifiers.B3_SECURITY_ID"));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM instrument_aliases WHERE id_type = 'B3_SECURITY_ID'"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM quarantine"));
    }

    [Fact]
    public async Task Next_line_waits_for_its_first_trading_day_and_then_takes_over_the_same_instrument()
    {
        await IngestAsync("friday", [Petr4(Previous, "2026-05-15"), Petr4(Current, "2026-05-15")]);
        var instrumentId = await TextAsync("SELECT instrument_id::text FROM instrument");
        Assert.Equal(Previous, await ResolvedAsync("identifiers.B3_SECURITY_ID"));

        Assert.Equal(1, await IngestAsync("monday", [Petr4(Previous, "2026-05-15"), Petr4(Current, "2026-05-18")]));

        Assert.Equal(Current, await ResolvedAsync("identifiers.B3_SECURITY_ID"));
        Assert.Equal(instrumentId, await TextAsync("SELECT instrument_id::text FROM instrument"));
    }

    [Fact]
    public async Task Same_ticker_with_another_isin_still_goes_to_quarantine()
    {
        await IngestAsync("b1", [Petr4(Current)]);
        var other = Petr4(Previous);
        other["isin"] = "BRENBRACNOR2";

        Assert.Equal(0, await IngestAsync("b2", [other]));

        Assert.Equal(1, await CountAsync("SELECT count(*) FROM quarantine"));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument_aliases WHERE id_type = 'B3_SECURITY_ID'"));
    }

    [Fact]
    public async Task Same_ticker_and_isin_in_another_market_goes_to_curation_and_joins_after_the_decision()
    {
        await IngestAsync("b1", [Petr4(Previous)]);
        var instrumentId = await TextAsync("SELECT instrument_id::text FROM instrument");
        var other = Petr4(Current);
        other["marketClassification"] = "OddLot";

        Assert.Equal(0, await IngestAsync("b2", [other]));

        Assert.Contains("outro mercado", await TextAsync("SELECT reason FROM quarantine"), StringComparison.Ordinal);
        var conflict = JsonSerializer.Deserialize<DqConflictDetected>(
            await TextAsync("SELECT payload::text FROM normalizer_outbox WHERE type = 'dq.conflict-detected'"))!;
        var known = conflict.Claims[0].Value.Deserialize<IdentityParty>(JsonSerializerOptions.Web)!;
        var incoming = conflict.Incoming!.Value.Deserialize<IdentityParty>(JsonSerializerOptions.Web)!;
        Assert.Equal(known.Name, conflict.InstrumentName);
        Assert.Equal(("Cash", Previous), (known.Market, known.CurrentLineId));
        Assert.Contains(new IdentityCode("B3_SECURITY_ID", Previous), known.Identifiers);
        Assert.Contains(new IdentityCode("TICKER", "PETR4"), known.Identifiers);
        Assert.Equal(("OddLot", null), (incoming.Market, incoming.CurrentLineId));
        Assert.Contains(new IdentityCode("B3_SECURITY_ID", Current), incoming.Identifiers);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument_aliases WHERE id_type = 'B3_SECURITY_ID'"));
        Assert.Equal(Previous, await ResolvedAsync("identifiers.B3_SECURITY_ID"));

        await DecideAsync(instrumentId, new CurationChoice("curator", null, null, null, instrumentId));

        Assert.Equal(1, await IngestAsync("b3", [other]));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM instrument_aliases WHERE id_type = 'B3_SECURITY_ID'"));
    }

    [Fact]
    public async Task New_ticker_with_the_same_isin_and_market_goes_to_curation_and_joins_after_the_decision()
    {
        _recordedAt = new DateTimeOffset(2026, 5, 14, 15, 0, 0, TimeSpan.Zero);
        await IngestAsync("b1", [Petr4(Previous)]);
        var instrumentId = await TextAsync("SELECT instrument_id::text FROM instrument");

        _recordedAt = new DateTimeOffset(2026, 5, 20, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal(0, await IngestAsync("b2", [Renamed("PETX4")]));

        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Contains("troca de ticker", await TextAsync("SELECT reason FROM quarantine"), StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM normalizer_outbox WHERE type = 'dq.conflict-detected'"));

        await DecideAsync(instrumentId, new CurationChoice("curator", null, null, null, instrumentId));

        Assert.Equal(1, await IngestAsync("b3", [Renamed("PETX4")]));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(Current, await ResolvedAsync("identifiers.B3_SECURITY_ID"));
        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();
        Assert.Contains(instrumentId, await ViewAsync(client, "TICKER", "PETX4"), StringComparison.Ordinal);

        // The old ticker ends on the first trading day of the new line, and still answers for the past.
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, "PETR4"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "PETR4", "2026-05-18"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, "PETR4", "2026-05-19"));
        Assert.Equal("PETR4:-2026-05-18,PETX4:2026-05-18-", await TickersAsync());

        // The curator already accepted the ticker: the field follows, without a second issue.
        Assert.Equal("PETX4", await ResolvedAsync("identifiers.TICKER"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM outbox WHERE type = 'dq.conflict-detected'"));

        // The decision is about PETX4 only: another ticker on the same line is still held.
        await IngestAsync("b4", [Renamed("PETY4")]);
        Assert.Equal("PETX4", await ResolvedAsync("identifiers.TICKER"));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM outbox WHERE type = 'dq.conflict-detected'"));
    }

    [Fact]
    public async Task Old_line_sent_again_does_not_bring_back_the_old_ticker()
    {
        await IngestAsync("b1", [Petr4(Previous), OddLot()]);
        var instrumentId = await TextAsync("SELECT instrument_id::text FROM instrument WHERE market = 'Cash'");
        await IngestAsync("b2", [Renamed("PETX4")]);
        await DecideAsync(instrumentId, new CurationChoice("curator", null, null, null, instrumentId));

        await IngestAsync("b3", [Petr4(Previous), Renamed("PETX4")]);
        await IngestAsync("b4", [Petr4(Previous)]);

        Assert.Equal("PETR4:-2026-05-18,PETR4F:-,PETX4:2026-05-18-", await TickersAsync());
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM quarantine WHERE resolved_at IS NULL"));

        // The exchange gives the free code to another company, and the old line is still sent.
        var reused = OtherLine("PETR4", CitedByOptions);
        reused["isin"] = "BRENBRACNOR2";
        await IngestAsync("b5", [reused]);
        await IngestAsync("b6", [Petr4(Previous), reused]);

        Assert.Equal(3, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM quarantine WHERE resolved_at IS NULL"));
        Assert.NotEqual(instrumentId, await TextAsync(
            "SELECT instrument_id::text FROM instrument_aliases WHERE id_value = 'PETR4' AND valid_to IS NULL"));
    }

    [Fact]
    public async Task Older_line_in_conflict_leaves_its_ticker_closed_and_keeps_the_current_one()
    {
        await IngestAsync("b1", [Renamed("PETX4")]);
        var instrumentId = await TextAsync("SELECT instrument_id::text FROM instrument");
        Assert.Equal(0, await IngestAsync("b2", [Petr4(Previous)]));

        await DecideAsync(instrumentId, new CurationChoice("curator", null, null, null, instrumentId));
        await IngestAsync("b3", [Petr4(Previous), Renamed("PETX4")]);

        Assert.Equal("PETR4:-2026-05-18,PETX4:-", await TickersAsync());
        Assert.Equal("PETX4", await ResolvedAsync("identifiers.TICKER"));
    }

    [Fact]
    public async Task Curator_says_it_is_another_instrument_and_the_next_batch_creates_it()
    {
        await IngestAsync("b1", [Petr4(Previous)]);
        var instrumentId = await TextAsync("SELECT instrument_id::text FROM instrument");
        Assert.Equal(0, await IngestAsync("b2", [Renamed("PETX4")]));

        await DecideAsync(
            instrumentId,
            new CurationChoice("curator", null, null, null, null, DqResolved.CreateInstrument));

        Assert.Equal(1, await IngestAsync("b3", [Renamed("PETX4")]));
        Assert.Equal(1, await IngestAsync("b4", [Petr4(Previous, "2026-12-25")]));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM quarantine"));
        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();
        Assert.NotEqual(await ViewAsync(client, "TICKER", "PETR4"), await ViewAsync(client, "TICKER", "PETX4"));

        // The decision is about PETX4 only.
        Assert.Equal(0, await IngestAsync("b5", [OtherLine("PETZ4", CitedByOptions)]));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM instrument"));
    }

    /// <summary>ENBR3F is a real sample; ENBR3 is simulated from it (samples/synthetic).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Round_lot_and_odd_lot_lines_are_two_instruments_of_the_same_security(bool reversed)
    {
        List<JsonNode> pair =
        [
            JsonNode.Parse(File.ReadAllBytes(InoaSamples.SyntheticPathOf("equity-enbr3.json")))!,
            JsonNode.Parse(File.ReadAllBytes(InoaSamples.PathOf("equities.json")))!,
        ];
        if (reversed)
            pair.Reverse();

        Assert.Equal(2, await IngestAsync("b1", [pair[0]]) + await IngestAsync("b2", [pair[1]]));
        await IngestAsync("b3", pair);

        Assert.Equal(2, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(1, await CountAsync("SELECT count(DISTINCT security_id) FROM instrument"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM quarantine"));

        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();
        var roundLot = await ViewAsync(client, "TICKER", "ENBR3");
        var oddLot = await ViewAsync(client, "TICKER", "ENBR3F");
        Assert.NotEqual(roundLot, oddLot);
        Assert.Equal(roundLot, await ViewAsync(client, "B3_SECURITY_ID", "999999999903"));
        Assert.Equal(oddLot, await ViewAsync(client, "B3_SECURITY_ID", "100000181903"));
        Assert.Equal("100", await ResolvedAsync("equity.lotSize"));

        using var byIsin = JsonDocument.Parse(
            await client.GetStringAsync("/instruments/by-alias?idType=ISIN&idValue=BRENBRACNOR2"));
        Assert.True(byIsin.RootElement.GetProperty("isAmbiguous").GetBoolean());
        Assert.Equal(2, byIsin.RootElement.GetProperty("instruments").GetArrayLength());
    }

    [Fact]
    public async Task Reproject_reaches_the_same_record_on_the_same_database_and_from_scratch()
    {
        var lines = Petr4();
        lines.Reverse();
        await IngestAsync("b1", lines);
        await IngestAsync("b2", [Petr4(Previous)]);
        var fields = await FieldsAsync();
        var events = await CountAsync("SELECT count(*) FROM outbox");

        await ReprojectAsync();

        Assert.Equal(fields, await FieldsAsync());
        Assert.Equal(events, await CountAsync("SELECT count(*) FROM outbox"));

        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        using (var normalizer = BuildNormalizer())
            await PrepareSchemasAsync(normalizer);
        _recordedAt = new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);
        await LandAsync("b1", lines);
        await LandAsync("b2", [Petr4(Previous)]);

        await ReprojectAsync();

        Assert.Equal(fields, await FieldsAsync());
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(6, await CountAsync("SELECT count(*) FROM instrument_read_alias WHERE id_type = 'B3_SECURITY_ID'"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM quarantine"));
    }

    /// <summary>The ISIN is the same in both lines, so it cannot choose the instrument.</summary>
    [Fact]
    public async Task Reproject_keeps_round_lot_and_odd_lot_apart()
    {
        await IngestAsync("b1", [Petr4(Current), OddLot()]);
        var instruments = await InstrumentFieldsAsync();
        var events = await CountAsync("SELECT count(*) FROM outbox");

        var result = await ReprojectAsync();

        Assert.Equal((2, 2, 0), (result.Applied, result.InstrumentIds.Count, result.Skipped));
        Assert.Equal(instruments, await InstrumentFieldsAsync());
        Assert.Equal(events, await CountAsync("SELECT count(*) FROM outbox"));
    }

    [Fact]
    public async Task Reproject_skips_the_line_in_conflict_and_applies_the_others()
    {
        await IngestAsync("b1", [Petr4(Previous)]);
        await IngestAsync("b2", [Renamed("PETX4"), OddLot()]);
        var instruments = await InstrumentFieldsAsync();

        var result = await ReprojectAsync();

        Assert.Equal((2, 1), (result.Applied, result.Skipped));
        Assert.Equal(instruments, await InstrumentFieldsAsync());
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM quarantine"));
    }

    [Fact]
    public async Task Reproject_after_a_ticker_change_does_not_bring_back_the_old_ticker()
    {
        await IngestAsync("b1", [Petr4(Previous), OddLot()]);
        var instrumentId = await TextAsync("SELECT instrument_id::text FROM instrument WHERE market = 'Cash'");
        await IngestAsync("b2", [Renamed("PETX4")]);
        await DecideAsync(instrumentId, new CurationChoice("curator", null, null, null, instrumentId));
        await IngestAsync("b3", [Petr4(Previous), Renamed("PETX4")]);
        var instruments = await InstrumentFieldsAsync();
        var tickers = await TickersAsync();

        await ReprojectAsync();

        Assert.Equal(tickers, await TickersAsync());
        Assert.Equal(instruments, await InstrumentFieldsAsync());
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM quarantine WHERE resolved_at IS NULL"));
    }

    private static List<JsonNode> Petr4() => Sample("equities-petr4.json", "PETR4");

    private static JsonNode Petr4(string securityId, string? reportDate = null)
    {
        var line = Petr4().Single(item => item["securityID"]!.GetValue<string>() == securityId);
        if (reportDate is not null)
            line["reportDate"] = reportDate + "T00:00:00.0000000Z";
        return line;
    }

    private static JsonNode Renamed(string ticker)
    {
        var line = Petr4(Current);
        line["symbol"] = ticker;
        return line;
    }

    private static JsonNode OddLot()
    {
        var line = Petr4(Current);
        line["symbol"] = "PETR4F";
        line["id"] = "odd-lot";
        line["securityID"] = "999999999904";
        line["marketClassification"] = "OddLot";
        return line;
    }

    private static JsonNode OtherLine(string ticker, string securityId)
    {
        var line = Petr4(securityId);
        line["symbol"] = ticker;
        return line;
    }

    /// <summary>
    /// Takes the conflict to the Quality, decides the issue and applies the decision in the Normalizer, on the clock of
    /// the batches.
    /// </summary>
    private async Task DecideAsync(string instrumentId, CurationChoice choice)
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await QualitySchema.ApplyAsync(dataSource);
        var conflict = JsonSerializer.Deserialize<DqConflictDetected>(
            await TextAsync("SELECT payload::text FROM normalizer_outbox WHERE type = 'dq.conflict-detected'"))!;
        var issues = new IssueStore(dataSource, TimeProvider.System);
        await issues.RecordConflictAsync(
            new EventEnvelope<object>(
                "conflict-1", EventTypes.DqConflictDetected, 1, instrumentId, _recordedAt, null, null, conflict),
            conflict,
            CancellationToken.None);
        var issue = Assert.Single(await issues.ListAsync(
            new IssueFilter(null, DqCategory.Identity, null, instrumentId, null, null), CancellationToken.None));
        Assert.True((await issues.AssignAsync(issue.IssueId, choice.Actor, choice.Actor, CancellationToken.None)).IsSuccess);
        Assert.True((await issues.DecideAsync(
            issue.IssueId, choice with { QuarantineId = issue.QuarantineId }, CancellationToken.None)).IsSuccess);

        var resolved = JsonSerializer.Deserialize<DqResolved>(await TextAsync("SELECT payload::text FROM quality_outbox"))!;
        await new IdentityDecisionApplier(dataSource, new InMemoryAliasCache(), new ManualTime(_recordedAt)).ApplyAsync(
            new EventEnvelope<DqResolved>(
                "decision-1", EventTypes.DqResolved, 1, instrumentId, _recordedAt, null, null, resolved));
    }

    private static List<JsonNode> Sample(string file, string symbol) =>
        JsonNode.Parse(File.ReadAllBytes(InoaSamples.PathOf("2026-12-24/" + file)))!.AsArray()
            .Where(item => item!["symbol"]!.GetValue<string>() == symbol)
            .Select(item => item!.DeepClone())
            .ToList();

    /// <summary>Lands the batch, normalizes it and applies what came out. Returns the number of candidates.</summary>
    private async Task<int> IngestAsync(string batchId, IReadOnlyList<JsonNode> items)
    {
        await LandAsync(batchId, items);
        using var normalizer = BuildNormalizer();
        await normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None);

        var master = new MasterTestBed(_connectionString);
        var channel = normalizer.Services.GetRequiredService<CandidateChannel>();
        var count = 0;
        for (; channel.TryRead(out var candidate); count++)
            await master.ApplyAsync(candidate!);
        return count;
    }

    private async Task LandAsync(string batchId, IReadOnlyList<JsonNode> items)
    {
        var payload = Encoding.UTF8.GetBytes(new JsonArray([.. items.Select(item => item.DeepClone())]).ToJsonString());
        var stored = await new LocalDiskRawStorage(_storagePath).PutAsync(payload, CancellationToken.None);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, "inoa", InoaFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, _recordedAt),
            CancellationToken.None);
        _recordedAt = _recordedAt.AddHours(1);
    }

    private async Task<ReprojectResult> ReprojectAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Master"] = _connectionString,
                ["Master:StoragePath"] = _storagePath,
            })
            .Build();
        var reprojector = ReprojectCommand.Create(
            configuration,
            await ReprojectCommand.LoadFieldPolicyAsync(configuration, CancellationToken.None),
            await ReprojectCommand.LoadSourceProfilesAsync(configuration, CancellationToken.None));
        return await reprojector.ReplaySourceAsync("inoa", null, CancellationToken.None);
    }

    private IHost BuildNormalizer()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = "Memory",
        });
        builder.Services.AddNormalizer(builder.Configuration);
        return builder.Build();
    }

    private async Task PrepareSchemasAsync(IHost normalizer)
    {
        await LandingSchema.ApplyAsync(_connectionString);
        await normalizer.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single()
            .StartAsync(CancellationToken.None);
        await new MasterTestBed(_connectionString).EnsureSchemaAsync();
    }

    private static async Task<string> ViewAsync(HttpClient client, string idType, string idValue)
    {
        using var body = JsonDocument.Parse(
            await client.GetStringAsync($"/instruments/by-alias?idType={idType}&idValue={idValue}"));
        return Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray()).GetRawText();
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string ticker, string? asOf = null)
    {
        using var response = await client.GetAsync(
            $"/instruments/by-alias?idType=TICKER&idValue={ticker}{(asOf is null ? "" : "&asOf=" + asOf)}");
        return response.StatusCode;
    }

    private Task<string> TickersAsync() =>
        TextAsync(
            """
            SELECT string_agg(concat(id_value, ':', valid_from, '-', valid_to), ',' ORDER BY id_value)
            FROM instrument_aliases
            WHERE id_type = 'TICKER'
            """);

    private Task<string> ResolvedAsync(string path) =>
        TextAsync($"SELECT value #>> '{{}}' FROM resolved_field WHERE path = '{path}' AND valid_to IS NULL ORDER BY recorded_at DESC LIMIT 1");

    private Task<string> FieldsAsync() =>
        TextAsync("SELECT string_agg(path || '=' || value::text, E'\\n' ORDER BY path) FROM instrument_read_field WHERE valid_to IS NULL");

    private Task<string> InstrumentFieldsAsync() =>
        TextAsync("SELECT string_agg(instrument_id || path || '=' || value::text, E'\\n' ORDER BY instrument_id, path) FROM instrument_read_field WHERE valid_to IS NULL");

    private async Task<long> CountAsync(string sql) => long.Parse(await TextAsync(sql));

    private async Task<string> TextAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync())!;
    }
}
