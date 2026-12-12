using Npgsql;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Inbox no PostgreSQL: lotes de <c>raw_batches</c> que ainda não foram normalizados.
/// </summary>
public sealed class NormalizerInbox(NpgsqlDataSource dataSource, TimeProvider time)
{
    public async Task<IReadOnlyList<StoredBatch>> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT b.batch_id, b.source_id, b.format, b.content_hash, b.object_uri, b.size_bytes, b.recorded_at
            FROM raw_batches b
            WHERE NOT EXISTS (
                SELECT 1 FROM normalizer_processed p WHERE p.batch_id = b.batch_id)
            ORDER BY b.recorded_at, b.batch_id
            """,
            connection);

        var pending = new List<StoredBatch>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            pending.Add(new StoredBatch(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt64(5),
                reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return pending;
    }

    public async Task AcknowledgeAsync(string batchId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(batchId))
            throw new ArgumentException("BatchId vazio.", nameof(batchId));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO normalizer_processed (batch_id, processed_at)
            VALUES (@batch_id, @processed_at)
            ON CONFLICT (batch_id) DO NOTHING
            """,
            connection);
        command.Parameters.AddWithValue("batch_id", batchId.Trim());
        command.Parameters.AddWithValue("processed_at", time.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
