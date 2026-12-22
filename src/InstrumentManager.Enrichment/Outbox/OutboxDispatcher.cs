using System.Diagnostics;
using System.Text.Json;
using InstrumentManager.Telemetry;
using Npgsql;

namespace InstrumentManager.Enrichment.Outbox;

/// <summary>
/// Publishes the pending rows in order and marks them in the transaction that locked them. If it fails halfway,
/// nothing is marked and the rows go out again.
/// </summary>
public sealed class OutboxDispatcher(NpgsqlDataSource dataSource, IOutboxPublisher publisher, TimeProvider time)
{
    public const int BatchSize = 100;

    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var pending = await LockPendingAsync(connection, transaction, cancellationToken);
        foreach (var message in pending)
        {
            using var activity = PipelineTracing.StartStage(
                "enrichment outbox publish", message.CorrelationId, message.TraceParent, ActivityKind.Producer);
            await publisher.PublishAsync(message, cancellationToken);
        }

        if (pending.Count > 0)
        {
            await using var command = new NpgsqlCommand(
                "UPDATE enrichment_outbox SET published_at = @now WHERE sequence = ANY(@sequences)", connection, transaction);
            command.Parameters.AddWithValue("now", time.GetUtcNow());
            command.Parameters.AddWithValue("sequences", pending.Select(message => message.Sequence).ToArray());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return pending.Count;
    }

    private static async Task<IReadOnlyList<OutboxMessage>> LockPendingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT sequence, event_id, type, schema_version, subject, occurred_at, correlation_id, causation_id,
                   payload::text, trace_parent
            FROM enrichment_outbox
            WHERE published_at IS NULL
            ORDER BY sequence
            LIMIT {BatchSize}
            FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction);
        var pending = new List<OutboxMessage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            pending.Add(new OutboxMessage(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetString(4),
                reader.GetFieldValue<DateTimeOffset>(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                JsonSerializer.Deserialize<JsonElement>(reader.GetString(8)),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return pending;
    }
}
