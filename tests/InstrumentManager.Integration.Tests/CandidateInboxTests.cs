using System.Net;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Normalizer e Master em hosts separados, ligados só pela <c>candidate_inbox</c> do PostgreSQL
/// (ADR "Candidate por inbox no PostgreSQL na Fase 0"). Cada host tem seu próprio container de DI:
/// nada passa de um para o outro em memória.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class CandidateInboxTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string CdbBatchId = "batch-cdb";

    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-inbox-" + Guid.NewGuid().ToString("n"));
    private string _connectionString = string.Empty;
    private IHost _normalizer = null!;
    private IHost _master = null!;

    private CandidateInbox MasterInbox => _master.Services.GetRequiredService<CandidateInbox>();

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _normalizer = BuildNormalizerHost();
        _master = BuildMasterHost();
        await LandingSchema.ApplyAsync(_connectionString);
        await StartInitializerAsync<NormalizerDatabaseInitializer>(_normalizer);
        await StartInitializerAsync<MasterDatabaseInitializer>(_master);
    }

    public Task DisposeAsync()
    {
        _normalizer.Dispose();
        _master.Dispose();
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SeparateHosts_TakeTheLandedCdbToTheQueryApi()
    {
        await LandAsync(CdbBatchId, "inoa", "cdb-cdbr260086u.json");

        await DrainNormalizerAsync();
        var drain = await MasterInbox.DrainAsync(CancellationToken.None);

        Assert.Equal(new CandidateInboxDrain(1, 0), drain);
        using var api = new QueryApiFactory(_connectionString);
        using var response = await api.CreateClient().GetAsync("/instruments/by-alias?idType=CETIP_CODE&idValue=CDBR260086U");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var instrument = Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray());
        Assert.Equal("CDB", instrument.GetProperty("kind").GetString());
    }

    [Fact]
    public async Task AppliedClaims_PointToTheLandingBatch()
    {
        await LandAsync(CdbBatchId, "inoa", "cdb-cdbr260086u.json");

        await DrainNormalizerAsync();
        await MasterInbox.DrainAsync(CancellationToken.None);

        Assert.True(await CountAsync("SELECT count(*) FROM claim") > 0);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM claim WHERE batch_id IS DISTINCT FROM @batch_id", ("batch_id", CdbBatchId)));
    }

    [Fact]
    public async Task NormalizingTheSameBatchAgain_KeepsASingleInboxItem()
    {
        await LandAsync(CdbBatchId, "inoa", "cdb-cdbr260086u.json");
        await DrainNormalizerAsync();
        await MasterInbox.DrainAsync(CancellationToken.None);

        await ExecuteAsync("DELETE FROM normalizer_processed");
        await DrainNormalizerAsync();

        Assert.Equal(1, await CountAsync("SELECT count(*) FROM candidate_inbox"));
        Assert.Equal(new CandidateInboxDrain(0, 0), await MasterInbox.DrainAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RedeliveredCandidate_AddsNoResolvedFieldOrEvent()
    {
        await LandAsync(CdbBatchId, "inoa", "cdb-cdbr260086u.json");
        await DrainNormalizerAsync();
        await MasterInbox.DrainAsync(CancellationToken.None);
        var resolvedBefore = await CountAsync("SELECT count(*) FROM resolved_field");
        var eventsBefore = await CountAsync("SELECT count(*) FROM outbox");

        await ExecuteAsync("UPDATE candidate_inbox SET processed_at = NULL");
        var redelivery = await MasterInbox.DrainAsync(CancellationToken.None);

        Assert.Equal(new CandidateInboxDrain(1, 0), redelivery);
        Assert.Equal(resolvedBefore, await CountAsync("SELECT count(*) FROM resolved_field"));
        Assert.Equal(eventsBefore, await CountAsync("SELECT count(*) FROM outbox"));
    }

    [Fact]
    public async Task CandidateWithoutInstrument_IsMarkedProcessedWithoutApplying()
    {
        // A Nelogica não cria instrumento: o candidate sai sem InstrumentId e a pendência fica no Normalizer.
        await LandAsync("batch-price", "nelogica", "equities.json");

        await DrainNormalizerAsync();
        var drain = await MasterInbox.DrainAsync(CancellationToken.None);

        Assert.Equal(new CandidateInboxDrain(1, 0), drain);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM candidate_inbox WHERE processed_at IS NULL"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM claim"));
    }

    [Fact]
    public async Task FailingCandidate_StaysInTheInboxWithoutBlockingTheOthers()
    {
        await InsertInboxItemAsync("broken", RecordedAt.AddDays(-1), processedAt: null, BrokenEnvelope("broken"));
        await LandAsync(CdbBatchId, "inoa", "cdb-cdbr260086u.json");
        await DrainNormalizerAsync();

        var first = await MasterInbox.DrainAsync(CancellationToken.None);
        var retry = await MasterInbox.DrainAsync(CancellationToken.None);

        Assert.Equal(new CandidateInboxDrain(1, 1), first);
        Assert.Equal(new CandidateInboxDrain(0, 1), retry);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM candidate_inbox WHERE processed_at IS NULL AND event_id = 'broken'"));
    }

    [Fact]
    public async Task Purge_RemovesOnlyItemsProcessedBeforeTheRetention()
    {
        var now = RecordedAt;
        await InsertInboxItemAsync("processed-10-days-ago", now.AddDays(-11), now.AddDays(-10), BrokenEnvelope("processed-10-days-ago"));
        await InsertInboxItemAsync("processed-1-day-ago", now.AddDays(-2), now.AddDays(-1), BrokenEnvelope("processed-1-day-ago"));
        await InsertInboxItemAsync("never-processed", now.AddDays(-30), processedAt: null, BrokenEnvelope("never-processed"));

        var purged = await PurgeAsync(days: 7, now);

        Assert.Equal(1, purged);
        Assert.Equal(["never-processed", "processed-1-day-ago"], await InboxEventIdsAsync());
    }

    [Fact]
    public async Task Purge_WithRetentionDisabled_KeepsEverything()
    {
        var now = RecordedAt;
        await InsertInboxItemAsync("processed-10-days-ago", now.AddDays(-11), now.AddDays(-10), BrokenEnvelope("processed-10-days-ago"));

        var purged = await PurgeAsync(days: 0, now);

        Assert.Equal(0, purged);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM candidate_inbox"));
    }

    private IHost BuildNormalizerHost()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = nameof(CandidateTransport.Inbox),
            // Shadow: em Production a Nelogica fica Off e o candidate de preço não nasce.
            ["DOTNET_ENVIRONMENT"] = "Development",
        });
        builder.Services.AddNormalizer(builder.Configuration);
        return builder.Build();
    }

    private IHost BuildMasterHost()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Master"] = _connectionString,
            ["Master:StoragePath"] = _storagePath,
        });
        builder.Services.AddMaster(builder.Configuration);
        return builder.Build();
    }

    private static Task StartInitializerAsync<TInitializer>(IHost host)
        where TInitializer : IHostedService =>
        host.Services.GetServices<IHostedService>().OfType<TInitializer>().Single().StartAsync(CancellationToken.None);

    private Task<int> DrainNormalizerAsync() =>
        _normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None);

    private async Task<int> PurgeAsync(int days, DateTimeOffset now)
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        var cleaner = new CandidateInboxCleaner(dataSource, RegistryConfigs.CandidateInboxRetention(days), new FixedTime(now));
        return await cleaner.PurgeAsync(CancellationToken.None);
    }

    private async Task LandAsync(string batchId, string sourceId, string fileName)
    {
        var payload = await File.ReadAllBytesAsync(InoaSamples.PathOf(fileName));
        var stored = await new LocalDiskRawStorage(_storagePath).PutAsync(payload, CancellationToken.None);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, sourceId, InoaFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, RecordedAt),
            CancellationToken.None);
    }

    /// <summary>
    /// Envelope bem formado que o Master rejeita: o InstrumentId não é UUID.
    /// </summary>
    private static string BrokenEnvelope(string eventId) =>
        JsonSerializer.Serialize(new EventEnvelope<InstrumentCandidate>(
            eventId,
            EventTypes.InstrumentCandidate,
            1,
            "TICKER:BROKEN",
            RecordedAt,
            "batch-broken",
            null,
            new InstrumentCandidate("not-a-uuid", "inoa", RecordedAt, 1, [], [])));

    private async Task InsertInboxItemAsync(
        string eventId,
        DateTimeOffset enqueuedAt,
        DateTimeOffset? processedAt,
        string envelope)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO candidate_inbox (event_id, correlation_id, subject, envelope, enqueued_at, processed_at)
            VALUES (@event_id, 'batch-test', 'TICKER:TEST', @envelope, @enqueued_at, @processed_at)
            """,
            connection);
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.Add(new NpgsqlParameter("envelope", NpgsqlDbType.Jsonb) { Value = envelope });
        command.Parameters.AddWithValue("enqueued_at", enqueuedAt);
        command.Parameters.Add(new NpgsqlParameter("processed_at", NpgsqlDbType.TimestampTz)
        {
            Value = processedAt is null ? DBNull.Value : processedAt.Value,
        });
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string[]> InboxEventIdsAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT event_id FROM candidate_inbox ORDER BY event_id", connection);
        var ids = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            ids.Add(reader.GetString(0));
        return ids.ToArray();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
