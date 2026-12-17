using System.Text.Json;
using InstrumentManager.Admin.Api.Outbox;
using InstrumentManager.Contracts;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>
/// SQL da <c>admin_outbox</c>. Todo evento do Admin.Api vai para o <c>im.admin.v1</c>, então o tópico não é gravado.
/// </summary>
internal static class OutboxSql
{
    public const int BatchSize = 100;

    /// <summary>Grava o evento na transação da mudança. O mesmo <c>EventId</c> não gera segunda linha.</summary>
    public static async Task InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        OutboxMessage message,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO admin_outbox (
                event_id, type, schema_version, subject, occurred_at, correlation_id, causation_id, payload)
            VALUES (
                @eventId, @type, @schemaVersion, @subject, @occurredAt, @correlationId, @causationId, @payload)
            ON CONFLICT (event_id) DO NOTHING
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("eventId", message.EventId);
        command.Parameters.AddWithValue("type", message.Type);
        command.Parameters.AddWithValue("schemaVersion", message.SchemaVersion);
        command.Parameters.AddWithValue("subject", message.Subject);
        command.Parameters.AddWithValue("occurredAt", message.OccurredAt);
        command.Parameters.AddWithValue("correlationId", (object?)message.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue("causationId", (object?)message.CausationId ?? DBNull.Value);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, message.Payload.GetRawText());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Trava as próximas linhas não publicadas, em ordem; outra instância pula as travadas.</summary>
    public static async Task<IReadOnlyList<OutboxMessage>> LockPendingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT event_id, type, schema_version, subject, occurred_at, correlation_id, causation_id, payload::text
            FROM admin_outbox
            WHERE published_at IS NULL
            ORDER BY occurred_at, event_id
            LIMIT {BatchSize}
            FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction);

        var pending = new List<OutboxMessage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            pending.Add(ReadMessage(reader));

        return pending;
    }

    public static async Task MarkPublishedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyList<OutboxMessage> published,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE admin_outbox SET published_at = @publishedAt WHERE event_id = ANY(@eventIds)",
            connection,
            transaction);
        command.Parameters.AddWithValue("publishedAt", publishedAt);
        command.Parameters.AddWithValue("eventIds", published.Select(message => message.EventId).ToArray());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static OutboxMessage ReadMessage(NpgsqlDataReader reader)
    {
        using var payload = JsonDocument.Parse(reader.GetString(7));
        return new OutboxMessage(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            Topics.Admin,
            payload.RootElement.Clone());
    }
}
