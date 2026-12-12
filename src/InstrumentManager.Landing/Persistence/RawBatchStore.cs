using Npgsql;

namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Persiste o índice <c>raw_batches</c>. O payload não entra na linha.
/// </summary>
public sealed class RawBatchStore(NpgsqlDataSource dataSource) : IRawBatchStore
{
    public async Task<RawBatch> SaveAsync(RawBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO raw_batches (
                batch_id, source_id, format, content_hash, object_uri, size_bytes, recorded_at)
            VALUES (
                @batch_id, @source_id, @format, @content_hash, @object_uri, @size_bytes, @recorded_at)
            ON CONFLICT (batch_id) DO NOTHING
            """,
            connection);
        Bind(insert, batch);
        await insert.ExecuteNonQueryAsync(cancellationToken);

        var stored = await FindAsync(connection, batch.BatchId, cancellationToken)
            ?? throw new InvalidOperationException($"O lote {batch.BatchId} não ficou gravado.");

        if (!SameMetadata(stored, batch))
            throw new InvalidOperationException($"O lote {batch.BatchId} já está gravado com outros metadados.");

        return stored;
    }

    public async Task<RawBatch?> FindAsync(string batchId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(batchId))
            throw new ArgumentException("BatchId vazio.", nameof(batchId));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await FindAsync(connection, batchId.Trim(), cancellationToken);
    }

    private static async Task<RawBatch?> FindAsync(
        NpgsqlConnection connection,
        string batchId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT batch_id, source_id, format, content_hash, object_uri, size_bytes, recorded_at
            FROM raw_batches
            WHERE batch_id = @batch_id
            """,
            connection);
        command.Parameters.AddWithValue("batch_id", batchId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new RawBatch(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5),
            reader.GetFieldValue<DateTimeOffset>(6));
    }

    private static void Bind(NpgsqlCommand command, RawBatch batch)
    {
        command.Parameters.AddWithValue("batch_id", batch.BatchId);
        command.Parameters.AddWithValue("source_id", batch.SourceId);
        command.Parameters.AddWithValue("format", batch.Format);
        command.Parameters.AddWithValue("content_hash", batch.Hash);
        command.Parameters.AddWithValue("object_uri", batch.ObjectUri);
        command.Parameters.AddWithValue("size_bytes", batch.Size);
        command.Parameters.AddWithValue("recorded_at", batch.RecordedAt);
    }

    private static bool SameMetadata(RawBatch stored, RawBatch incoming) =>
        stored.SourceId == incoming.SourceId
        && stored.Format == incoming.Format
        && stored.Hash == incoming.Hash
        && stored.ObjectUri == incoming.ObjectUri
        && stored.Size == incoming.Size;
}
