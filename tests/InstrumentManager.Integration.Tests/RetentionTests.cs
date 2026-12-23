using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Retention;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class RetentionTests(PostgresFixture postgres) : IAsyncLifetime, IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-retention-" + Guid.NewGuid().ToString("n"));
    private string _connectionString = string.Empty;

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Short_deadlines_delete_the_batch_without_cadastral_change_and_keep_the_one_with_change()
    {
        await LandingSchema.ApplyAsync(_connectionString);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        var storage = new LocalDiskRawStorage(_storagePath);
        var store = new RawBatchStore(dataSource);

        var stale = await LandAsync(store, storage, "stale-plain.json", "equities-plain.json", Now.AddDays(-2), cadastralChange: false);
        await LandAsync(store, storage, "latest-plain.json", "equities-plain.json", Now.AddHours(-1), cadastralChange: false);
        var changed = await LandAsync(store, storage, "stale-changed.json", "equities-changed.json", Now.AddDays(-2), cadastralChange: true);
        await LandAsync(store, storage, "latest-changed.json", "equities-changed.json", Now.AddHours(-1), cadastralChange: false);

        var deleted = await Cleaner(dataSource, storage, store, withChangeDays: 10, withoutChangeDays: 1).PurgeAsync(CancellationToken.None);

        Assert.Equal(1, deleted);
        Assert.Null(await store.FindAsync(stale.BatchId, CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(_storagePath, stale.Hash)));
        Assert.NotNull(await store.FindAsync(changed.BatchId, CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(_storagePath, changed.Hash)));
    }

    [Fact]
    public async Task Last_batch_of_the_key_and_batch_of_a_current_claim_are_kept()
    {
        await LandingSchema.ApplyAsync(_connectionString);
        await IdentitySchema.ApplyAsync(_connectionString);
        await MasterSchema.ApplyAsync(_connectionString);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        var storage = new LocalDiskRawStorage(_storagePath);
        var store = new RawBatchStore(dataSource);

        var latest = await LandAsync(store, storage, "only.json", "only.json", Now.AddDays(-40), cadastralChange: false);
        var referenced = await LandAsync(store, storage, "held.json", "held.json", Now.AddDays(-40), cadastralChange: false);
        await LandAsync(store, storage, "held-latest.json", "held.json", Now.AddHours(-1), cadastralChange: true);
        await ReferenceAsync(referenced.BatchId);

        await Cleaner(dataSource, storage, store, withChangeDays: 10, withoutChangeDays: 1).PurgeAsync(CancellationToken.None);

        Assert.NotNull(await store.FindAsync(latest.BatchId, CancellationToken.None));
        Assert.NotNull(await store.FindAsync(referenced.BatchId, CancellationToken.None));
    }

    [Fact]
    public async Task Published_outbox_older_than_the_policy_is_deleted_and_pending_stays()
    {
        await IdentitySchema.ApplyAsync(_connectionString);
        await MasterSchema.ApplyAsync(_connectionString);
        await InsertOutboxAsync("evt-old", Now.AddDays(-10), Now.AddDays(-9));
        await InsertOutboxAsync("evt-pending", Now.AddDays(-10), publishedAt: null);
        await InsertOutboxAsync("evt-recent", Now.AddDays(-1), Now.AddHours(-2));

        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        var cleaner = new OutboxCleaner(dataSource, Retention(withChangeDays: 10, withoutChangeDays: 1, outboxDays: 7), new FixedTime(Now));

        Assert.Equal(1, await cleaner.PurgeAsync(CancellationToken.None));
        Assert.Equal(["evt-pending", "evt-recent"], await OutboxIdsAsync());
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private LandingRetentionCleaner Cleaner(
        NpgsqlDataSource dataSource,
        LocalDiskRawStorage storage,
        RawBatchStore store,
        int withChangeDays,
        int withoutChangeDays) =>
        new(
            store,
            storage,
            new CurrentClaimBatches(dataSource),
            Retention(withChangeDays, withoutChangeDays, outboxDays: 0),
            new FixedTime(Now));

    private static IRegistryConfig<RetentionPolicy> Retention(int withChangeDays, int withoutChangeDays, int outboxDays) =>
        new CodeDefaultRegistryConfig<RetentionPolicy>(
            RegistryItems.RetentionPolicy with
            {
                CodeDefault = new RetentionPolicy(
                    [new SourceRetention("inoa", withChangeDays, withoutChangeDays)],
                    DefaultRetention.KeepAll,
                    candidateInboxDays: 7,
                    outboxDays),
            });

    private static async Task<RawBatch> LandAsync(
        RawBatchStore store,
        LocalDiskRawStorage storage,
        string payloadText,
        string fileName,
        DateTimeOffset recordedAt,
        bool cadastralChange)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes($$"""{"symbol":"{{payloadText}}"}""");
        var stored = await storage.PutAsync(payload, CancellationToken.None);
        var batchId = PayloadDigest.BatchId(stored.Hash, fileName);
        return await store.SaveAsync(
            new RawBatch(
                batchId,
                "inoa",
                "inoa.json",
                stored.Hash,
                stored.ObjectUri,
                stored.Size,
                recordedAt,
                stored.Hash,
                cadastralChange),
            CancellationToken.None);
    }

    private async Task ReferenceAsync(string batchId)
    {
        var instrumentId = Guid.CreateVersion7();
        var claimId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using (var instrument = new NpgsqlCommand(
            """
            INSERT INTO instrument (instrument_id, kind, subtype, status, name, currency)
            VALUES (@instrument_id, 'Equity', NULL, 'Active', 'ENBR3', 'BRL')
            """,
            connection))
        {
            instrument.Parameters.AddWithValue("instrument_id", instrumentId);
            await instrument.ExecuteNonQueryAsync();
        }

        await using (var claim = new NpgsqlCommand(
            """
            INSERT INTO claim (
                claim_id, instrument_id, path, value, source_id, observed_at, recorded_at,
                confidence, valid_from, valid_to, batch_id, mode)
            VALUES (
                @claim_id, @instrument_id, 'name', '"ENBR3"'::jsonb, 'inoa', @at, @at,
                1, DATE '2026-12-01', NULL, @batch_id, 'Active')
            """,
            connection))
        {
            claim.Parameters.AddWithValue("claim_id", claimId);
            claim.Parameters.AddWithValue("instrument_id", instrumentId);
            claim.Parameters.AddWithValue("at", Now);
            claim.Parameters.AddWithValue("batch_id", batchId);
            await claim.ExecuteNonQueryAsync();
        }

        await using var resolved = new NpgsqlCommand(
            """
            INSERT INTO resolved_field (
                instrument_id, path, value, winning_claim_id, valid_from, valid_to, recorded_at)
            VALUES (
                @instrument_id, 'name', '"ENBR3"'::jsonb, @claim_id, DATE '2026-12-01', NULL, @at)
            """,
            connection);
        resolved.Parameters.AddWithValue("instrument_id", instrumentId);
        resolved.Parameters.AddWithValue("claim_id", claimId);
        resolved.Parameters.AddWithValue("at", Now);
        await resolved.ExecuteNonQueryAsync();
    }

    private async Task InsertOutboxAsync(string eventId, DateTimeOffset occurredAt, DateTimeOffset? publishedAt)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO outbox (
                event_id, type, schema_version, subject, occurred_at, payload, published_at)
            VALUES (
                @event_id, 'instrument.updated', 1, @subject, @occurred_at, '{}'::jsonb, @published_at)
            """,
            connection);
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.AddWithValue("subject", Guid.CreateVersion7().ToString());
        command.Parameters.AddWithValue("occurred_at", occurredAt);
        command.Parameters.AddWithValue("published_at", (object?)publishedAt ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string[]> OutboxIdsAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT event_id FROM outbox ORDER BY event_id", connection);
        var ids = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            ids.Add(reader.GetString(0));

        return [.. ids];
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
