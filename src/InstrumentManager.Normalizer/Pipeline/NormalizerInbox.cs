using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Inbox no PostgreSQL: lotes de <c>raw_batches</c> que ainda não foram normalizados. Lote que falhou só volta
/// na hora da próxima tentativa, e o que está em quarentena não volta sozinho.
/// </summary>
public sealed class NormalizerInbox(NpgsqlDataSource dataSource, TimeProvider time)
{
    public async Task<IReadOnlyList<StoredBatch>> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT b.batch_id, b.source_id, b.format, b.content_hash, b.object_uri, b.size_bytes, b.recorded_at,
                   b.trace_parent
            FROM raw_batches b
            WHERE NOT EXISTS (
                SELECT 1 FROM normalizer_processed p WHERE p.batch_id = b.batch_id)
              AND NOT EXISTS (
                SELECT 1 FROM normalizer_attempt a
                WHERE a.batch_id = b.batch_id
                  AND (a.next_attempt_at IS NULL OR a.next_attempt_at > @now))
            ORDER BY b.recorded_at, b.batch_id
            """,
            connection);
        command.Parameters.AddWithValue("now", time.GetUtcNow());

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
                reader.GetFieldValue<DateTimeOffset>(6),
                reader.IsDBNull(7) ? null : reader.GetString(7)));
        }

        return pending;
    }

    /// <summary>
    /// Marks the batch as normalized and, in the same transaction, queues its summary in the
    /// <c>normalizer_outbox</c> and clears its failed attempts. Only the first ack queues it: a batch acked twice keeps one summary.
    /// </summary>
    public async Task AcknowledgeAsync(StoredBatch batch, IngestBatchNormalized summary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(summary);
        if (string.IsNullOrWhiteSpace(batch.BatchId))
            throw new ArgumentException("BatchId vazio.", nameof(batch));

        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var processed = new NpgsqlCommand(
            """
            INSERT INTO normalizer_processed (batch_id, processed_at)
            VALUES (@batch_id, @processed_at)
            ON CONFLICT (batch_id) DO NOTHING
            """,
            connection,
            transaction))
        {
            processed.Parameters.AddWithValue("batch_id", batch.BatchId.Trim());
            processed.Parameters.AddWithValue("processed_at", now);
            if (await processed.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await transaction.CommitAsync(cancellationToken);
                return;
            }
        }

        await using (var attempt = new NpgsqlCommand(
            "DELETE FROM normalizer_attempt WHERE batch_id = @batch_id",
            connection,
            transaction))
        {
            attempt.Parameters.AddWithValue("batch_id", batch.BatchId.Trim());
            await attempt.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var outbox = new NpgsqlCommand(
            """
            INSERT INTO normalizer_outbox (
                event_id, type, schema_version, subject, occurred_at, correlation_id, payload, trace_parent)
            VALUES (
                @event_id, @type, @schema_version, @subject, @occurred_at, @correlation_id, @payload, @trace_parent)
            """,
            connection,
            transaction))
        {
            outbox.Parameters.AddWithValue("event_id", Guid.CreateVersion7().ToString());
            outbox.Parameters.AddWithValue("type", EventTypes.IngestBatchNormalized);
            outbox.Parameters.AddWithValue("schema_version", SchemaFiles.LatestOf(EventTypes.IngestBatchNormalized).Version);
            outbox.Parameters.AddWithValue("subject", $"{batch.SourceId}:{batch.BatchId}");
            outbox.Parameters.AddWithValue("occurred_at", now);
            outbox.Parameters.AddWithValue("correlation_id", batch.BatchId);
            outbox.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(summary) });
            outbox.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
            await outbox.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
