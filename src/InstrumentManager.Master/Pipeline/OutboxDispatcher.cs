using System.Text.Json;
using InstrumentManager.Telemetry;
using Npgsql;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Publica linhas ainda não enviadas e marca <c>published_at</c>. Um EventId não sai duas vezes.
/// Cada mensagem sai num span filho do <c>traceparent</c> gravado com ela, o que fecha o trace do lote na publicação.
/// </summary>
public sealed class OutboxDispatcher(NpgsqlDataSource dataSource, IOutboxPublisher publisher, TimeProvider time)
{
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var pending = await LoadAsync(connection, transaction, cancellationToken);
        if (pending.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return 0;
        }

        foreach (var message in pending)
        {
            using var activity = PipelineTracing.StartStage(
                $"outbox {message.Type}", message.CorrelationId, message.TraceParent);
            await publisher.PublishAsync(message, cancellationToken);
        }

        await MarkAsync(connection, transaction, pending, time.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return pending.Count;
    }

    private static async Task<IReadOnlyList<OutboxMessage>> LoadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        var pending = new List<OutboxMessage>();
        await using var command = new NpgsqlCommand(
            """
            SELECT event_id, type, schema_version, subject, occurred_at,
                   correlation_id, causation_id, payload::text, trace_parent
            FROM outbox
            WHERE published_at IS NULL
            ORDER BY occurred_at
            LIMIT 100
            FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            using var payload = JsonDocument.Parse(reader.GetString(7));
            pending.Add(new OutboxMessage(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetFieldValue<DateTimeOffset>(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                OutboxTopics.For(reader.GetString(1)),
                payload.RootElement.Clone(),
                reader.IsDBNull(8) ? null : reader.GetString(8)));
        }

        return pending;
    }

    private static async Task MarkAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyList<OutboxMessage> pending,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE outbox
            SET published_at = @published_at
            WHERE event_id = ANY(@event_ids) AND published_at IS NULL
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("published_at", publishedAt);
        command.Parameters.Add(new NpgsqlParameter("event_ids", pending.Select(message => message.EventId).ToArray()));
        var updated = await command.ExecuteNonQueryAsync(cancellationToken);
        if (updated != pending.Count)
            throw new InvalidOperationException("A outbox mudou durante a publicação.");
    }
}
