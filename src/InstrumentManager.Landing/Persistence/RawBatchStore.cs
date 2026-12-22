using InstrumentManager.Landing.Storage;
using InstrumentManager.Telemetry;
using Npgsql;

namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Persiste o índice <c>raw_batches</c>. O payload não entra na linha. A linha guarda também o <c>traceparent</c>
/// do span corrente, de onde o Normalizer continua o trace do lote.
/// </summary>
public sealed class RawBatchStore(NpgsqlDataSource dataSource) : IRawBatchStore
{
    private const string Columns =
        "batch_id, source_id, format, content_hash, object_uri, size_bytes, recorded_at, cadastral_hash, cadastral_change";

    public async Task<RawBatch> SaveAsync(RawBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO raw_batches (
                batch_id, source_id, format, content_hash, object_uri, size_bytes, recorded_at,
                cadastral_hash, cadastral_change, trace_parent)
            VALUES (
                @batch_id, @source_id, @format, @content_hash, @object_uri, @size_bytes, @recorded_at,
                @cadastral_hash, @cadastral_change, @trace_parent)
            ON CONFLICT (batch_id) DO NOTHING
            """,
            connection);
        Bind(insert, batch);
        insert.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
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

    public async Task<string?> FindLatestCadastralHashAsync(
        string sourceId,
        string batchKey,
        string excludeBatchId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
            throw new ArgumentException("SourceId vazio.", nameof(sourceId));
        if (string.IsNullOrWhiteSpace(batchKey))
            throw new ArgumentException("Chave do lote vazia.", nameof(batchKey));
        if (string.IsNullOrWhiteSpace(excludeBatchId))
            throw new ArgumentException("BatchId vazio.", nameof(excludeBatchId));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT cadastral_hash
            FROM raw_batches
            WHERE source_id = @source_id
              AND batch_id <> @exclude_batch_id
              AND CASE
                    WHEN position(':' in batch_id) > 0 THEN substr(batch_id, position(':' in batch_id) + 1)
                    ELSE batch_id
                  END = @batch_key
            ORDER BY recorded_at DESC, batch_id DESC
            LIMIT 1
            """,
            connection);
        command.Parameters.AddWithValue("source_id", sourceId.Trim());
        command.Parameters.AddWithValue("batch_key", batchKey.Trim());
        command.Parameters.AddWithValue("exclude_batch_id", excludeBatchId.Trim());

        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        return scalar is string hash ? hash : null;
    }

    public async Task<IReadOnlyList<RawBatch>> FindBySourceAsync(
        string sourceId,
        DateOnly? since,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
            throw new ArgumentException("SourceId vazio.", nameof(sourceId));

        var sql = since is null
            ? $"""
              SELECT {Columns}
              FROM raw_batches
              WHERE source_id = @source_id
              ORDER BY recorded_at, batch_id
              """
            : $"""
              SELECT {Columns}
              FROM raw_batches
              WHERE source_id = @source_id AND recorded_at >= @since
              ORDER BY recorded_at, batch_id
              """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("source_id", sourceId.Trim());
        if (since is { } date)
        {
            var startOfDayUtc = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            command.Parameters.AddWithValue("since", startOfDayUtc);
        }

        var batches = new List<RawBatch>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            batches.Add(Read(reader));

        return batches;
    }

    public async Task<IReadOnlyList<RawBatch>> ListAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            $"""
            SELECT {Columns}
            FROM raw_batches
            ORDER BY recorded_at, batch_id
            """,
            connection);

        var batches = new List<RawBatch>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            batches.Add(Read(reader));

        return batches;
    }

    public async Task DeleteAsync(string batchId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(batchId))
            throw new ArgumentException("BatchId vazio.", nameof(batchId));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "DELETE FROM raw_batches WHERE batch_id = @batch_id",
            connection);
        command.Parameters.AddWithValue("batch_id", batchId.Trim());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> CountByHashAsync(string contentHash, CancellationToken cancellationToken)
    {
        var hash = ContentHash.Normalize(contentHash);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM raw_batches WHERE content_hash = @content_hash",
            connection);
        command.Parameters.AddWithValue("content_hash", hash);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<RawBatch?> FindAsync(
        NpgsqlConnection connection,
        string batchId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT {Columns}
            FROM raw_batches
            WHERE batch_id = @batch_id
            """,
            connection);
        command.Parameters.AddWithValue("batch_id", batchId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return Read(reader);
    }

    private static RawBatch Read(NpgsqlDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5),
            reader.GetFieldValue<DateTimeOffset>(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetBoolean(8));

    private static void Bind(NpgsqlCommand command, RawBatch batch)
    {
        command.Parameters.AddWithValue("batch_id", batch.BatchId);
        command.Parameters.AddWithValue("source_id", batch.SourceId);
        command.Parameters.AddWithValue("format", batch.Format);
        command.Parameters.AddWithValue("content_hash", batch.Hash);
        command.Parameters.AddWithValue("object_uri", batch.ObjectUri);
        command.Parameters.AddWithValue("size_bytes", batch.Size);
        command.Parameters.AddWithValue("recorded_at", batch.RecordedAt);
        command.Parameters.AddWithValue("cadastral_hash", (object?)batch.CadastralHash ?? DBNull.Value);
        command.Parameters.AddWithValue("cadastral_change", (object?)batch.CadastralChange ?? DBNull.Value);
    }

    private static bool SameMetadata(RawBatch stored, RawBatch incoming) =>
        stored.SourceId == incoming.SourceId
        && stored.Format == incoming.Format
        && stored.Hash == incoming.Hash
        && stored.ObjectUri == incoming.ObjectUri
        && stored.Size == incoming.Size;
}
