using InstrumentManager.Landing.Persistence;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class RawBatchSchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Migration_is_idempotent_and_rejects_a_hash_that_is_not_sha256()
    {
        await LandingSchema.ApplyAsync(postgres.ConnectionString);
        await LandingSchema.ApplyAsync(postgres.ConnectionString);

        await using var connection = await OpenAsync();
        var conflict = await Assert.ThrowsAsync<PostgresException>(() => InsertRawAsync(connection, "zz"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, conflict.SqlState);
    }

    [Fact]
    public async Task Save_persists_metadata_once_per_batch_and_allows_the_same_hash_on_another_batch()
    {
        await LandingSchema.ApplyAsync(postgres.ConnectionString);
        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        var store = new RawBatchStore(dataSource);

        var hash = new string('a', 64);
        var recordedAt = new DateTimeOffset(2026, 12, 12, 3, 0, 0, TimeSpan.Zero);
        var batch = new RawBatch(
            "batch-equities",
            "inoa",
            "inoa.json.v1",
            hash,
            "file:///tmp/" + hash,
            18,
            recordedAt);

        var first = await store.SaveAsync(batch, CancellationToken.None);
        var second = await store.SaveAsync(
            new RawBatch(batch.BatchId, batch.SourceId, batch.Format, batch.Hash, batch.ObjectUri, batch.Size, recordedAt.AddHours(1)),
            CancellationToken.None);

        Assert.Equal(first, second);
        Assert.Equal(recordedAt, second.RecordedAt);
        Assert.Equal(batch.BatchId, (await store.FindAsync(batch.BatchId, CancellationToken.None))!.BatchId);

        var other = await store.SaveAsync(
            new RawBatch("batch-equities-offset", "inoa", batch.Format, hash, batch.ObjectUri, batch.Size, recordedAt),
            CancellationToken.None);
        Assert.Equal(hash, other.Hash);

        await using var connection = await OpenAsync();
        Assert.Equal(1, await CountAsync(connection, batch.BatchId));

        var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.SaveAsync(
                new RawBatch(batch.BatchId, "nelogica", batch.Format, new string('b', 64), batch.ObjectUri, batch.Size, recordedAt),
                CancellationToken.None));
        Assert.Contains(batch.BatchId, conflict.Message, StringComparison.Ordinal);
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task InsertRawAsync(NpgsqlConnection connection, string hash)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO raw_batches (
                batch_id, source_id, format, content_hash, object_uri, size_bytes, recorded_at)
            VALUES (@batch_id, 'inoa', 'inoa.json.v1', @hash, 'file:///tmp/x', 1, now())
            """,
            connection);
        command.Parameters.AddWithValue("batch_id", "bad-" + Guid.NewGuid().ToString("n"));
        command.Parameters.AddWithValue("hash", hash);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> CountAsync(NpgsqlConnection connection, string batchId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM raw_batches WHERE batch_id = @batch_id",
            connection);
        command.Parameters.AddWithValue("batch_id", batchId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
