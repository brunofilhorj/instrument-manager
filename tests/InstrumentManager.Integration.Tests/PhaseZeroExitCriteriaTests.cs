using System.Net;
using System.Text.Json;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Critérios de saída da Fase 0 (AGENTS.md) com os samples reais do Inoa. Os lotes entram pelo Landing,
/// passam pelo Normalizer e pelo Master e são lidos na Query API, sem instrumento montado à mão.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PhaseZeroExitCriteriaTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string FundsBatchId = "batch-funds";

    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private static readonly (string BatchId, string FileName)[] LandedBatches =
    [
        ("batch-equities", "equities.json"),
        ("batch-cdb", "cdb-cdbr260086u.json"),
        ("batch-etf", "debts-etf-idkaetf11.json"),
        (FundsBatchId, "funds.json"),
    ];

    private static readonly (string IdType, string IdValue, string Kind)[] InScopeInstruments =
    [
        ("TICKER", "ENBR3F", "Equity"),
        ("CETIP_CODE", "CDBR260086U", "CDB"),
        ("TICKER", "IDKAETF11", "ETF"),
    ];

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-exit-" + Guid.NewGuid().ToString("n"));
    private readonly RecordingLoggerProvider _logs = new();
    private string _connectionString = string.Empty;

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task InScopeSamples_AreQueryableByAliasAndById()
    {
        await IngestSamplesAsync();
        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();

        foreach (var (idType, idValue, kind) in InScopeInstruments)
        {
            var byAlias = await SingleByAliasAsync(client, idType, idValue);
            Assert.Equal(kind, byAlias.GetProperty("kind").GetString());

            var instrumentId = byAlias.GetProperty("instrumentId").GetString();
            using var byId = await GetJsonAsync(client, $"/instruments/{instrumentId}");
            Assert.Equal(byAlias.GetProperty("version").GetInt64(), byId.RootElement.GetProperty("version").GetInt64());
        }
    }

    [Fact]
    public async Task FundSample_IsIgnoredWithAReasonAndCreatesNoInstrument()
    {
        await IngestSamplesAsync();

        Assert.Equal(InScopeInstruments.Length, await CountInstrumentsAsync());
        Assert.Contains(_logs.Messages, message =>
            message.Contains(FundsBatchId, StringComparison.Ordinal)
            && message.Contains("source profile", StringComparison.Ordinal)
            && message.Contains("Off", StringComparison.Ordinal));
    }

    [Fact]
    public async Task History_AnswersForTheRecordedDayAndNotBeforeIt()
    {
        await IngestSamplesAsync();
        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();
        var instrumentId = (await SingleByAliasAsync(client, "CETIP_CODE", "CDBR260086U")).GetProperty("instrumentId").GetString();
        var recordedDay = DateOnly.FromDateTime(RecordedAt.UtcDateTime);

        using var onRecordedDay = await client.GetAsync($"/instruments/{instrumentId}?asOf={recordedDay:yyyy-MM-dd}");
        using var dayBefore = await client.GetAsync($"/instruments/{instrumentId}?asOf={recordedDay.AddDays(-1):yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.OK, onRecordedDay.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, dayBefore.StatusCode);
    }

    [Fact]
    public async Task ReplayFromLanding_ReproducesTheSameConsolidatedView()
    {
        await IngestSamplesAsync();
        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();
        var viewsBefore = await ConsolidatedViewsAsync(client);
        var eventsBefore = await CountOutboxAsync();

        var configuration = MasterConfiguration();
        var reprojector = ReprojectCommand.Create(
            configuration,
            await ReprojectCommand.LoadFieldPolicyAsync(configuration, CancellationToken.None),
            await ReprojectCommand.LoadSourceProfilesAsync(configuration, CancellationToken.None));
        foreach (var (batchId, _) in LandedBatches.Where(batch => batch.BatchId != FundsBatchId))
            await reprojector.ReplayBatchAsync(batchId, null, CancellationToken.None);

        Assert.Equal(viewsBefore, await ConsolidatedViewsAsync(client));
        Assert.Equal(eventsBefore, await CountOutboxAsync());
    }

    /// <summary>
    /// Grava os lotes no Landing, drena o Normalizer e aplica cada candidate no Master.
    /// </summary>
    private async Task IngestSamplesAsync()
    {
        using var normalizer = BuildNormalizerHost();
        await PrepareSchemasAsync(normalizer);

        foreach (var (batchId, fileName) in LandedBatches)
            await LandAsync(batchId, fileName);

        await normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None);

        var master = new MasterTestBed(_connectionString);
        var candidates = normalizer.Services.GetRequiredService<CandidateChannel>();
        while (candidates.TryRead(out var candidate))
            await master.ApplyAsync(candidate!);
    }

    private IHost BuildNormalizerHost()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = "Memory",
        });
        builder.Logging.AddProvider(_logs);
        builder.Services.AddNormalizer(builder.Configuration);
        return builder.Build();
    }

    private async Task PrepareSchemasAsync(IHost normalizer)
    {
        await LandingSchema.ApplyAsync(_connectionString);
        var initializer = normalizer.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single();
        await initializer.StartAsync(CancellationToken.None);
        await new MasterTestBed(_connectionString).EnsureSchemaAsync();
    }

    private async Task LandAsync(string batchId, string fileName)
    {
        var payload = await File.ReadAllBytesAsync(InoaSamples.PathOf(fileName));
        var stored = await new LocalDiskRawStorage(_storagePath).PutAsync(payload, CancellationToken.None);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, "inoa", InoaFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, RecordedAt),
            CancellationToken.None);
    }

    private IConfiguration MasterConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Master"] = _connectionString,
                ["Master:StoragePath"] = _storagePath,
            })
            .Build();

    private static async Task<IReadOnlyList<string>> ConsolidatedViewsAsync(HttpClient client)
    {
        var views = new List<string>();
        foreach (var (idType, idValue, _) in InScopeInstruments)
            views.Add(await client.GetStringAsync($"/instruments/by-alias?idType={idType}&idValue={idValue}"));
        return views;
    }

    private static async Task<JsonElement> SingleByAliasAsync(HttpClient client, string idType, string idValue)
    {
        using var body = await GetJsonAsync(client, $"/instruments/by-alias?idType={idType}&idValue={idValue}");
        return Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray()).Clone();
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string uri)
    {
        using var response = await client.GetAsync(uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private Task<long> CountInstrumentsAsync() => CountAsync("SELECT count(*) FROM instrument");

    private Task<long> CountOutboxAsync() => CountAsync("SELECT count(*) FROM outbox");

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
