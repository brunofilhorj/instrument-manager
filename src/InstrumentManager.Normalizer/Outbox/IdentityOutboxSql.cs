using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Normalizer.Outbox;

internal static class IdentityOutboxSql
{
    public const int BatchSize = 100;

    /// <summary>An event with an id already queued is ignored. Without <paramref name="eventId"/>, the event gets a new one.</summary>
    public static async Task InsertAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string type,
        string subject,
        DateTimeOffset occurredAt,
        string? correlationId,
        T payload,
        CancellationToken cancellationToken,
        string? eventId = null)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO normalizer_outbox (
                event_id, type, schema_version, subject, occurred_at, correlation_id, payload, trace_parent)
            VALUES (
                @event_id, @type, @schema_version, @subject, @occurred_at, @correlation_id, @payload, @trace_parent)
            ON CONFLICT (event_id) DO NOTHING
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("event_id", eventId ?? Guid.CreateVersion7().ToString());
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("schema_version", SchemaFiles.LatestOf(type).Version);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("occurred_at", occurredAt);
        command.Parameters.AddWithValue("correlation_id", (object?)correlationId ?? DBNull.Value);
        command.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(payload) });
        command.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<IReadOnlyList<IdentityOutboxMessage>> LockPendingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT event_id, type, schema_version, subject, occurred_at, correlation_id, causation_id, payload::text,
                   trace_parent
            FROM normalizer_outbox
            WHERE published_at IS NULL
            ORDER BY occurred_at, event_id
            LIMIT {BatchSize}
            FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction);

        var pending = new List<IdentityOutboxMessage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            pending.Add(Read(reader));

        return pending;
    }

    public static async Task MarkPublishedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyList<IdentityOutboxMessage> published,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE normalizer_outbox SET published_at = @publishedAt WHERE event_id = ANY(@eventIds)",
            connection,
            transaction);
        command.Parameters.AddWithValue("publishedAt", publishedAt);
        command.Parameters.AddWithValue("eventIds", published.Select(message => message.EventId).ToArray());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static string TopicFor(string type) => type switch
    {
        EventTypes.DqConflictDetected or EventTypes.DqConflictCleared => Topics.Dq,
        EventTypes.IngestBatchNormalized => Topics.Ingest,
        EventTypes.EnrichmentReceived => Topics.EnrichmentReceived,
        _ => throw new InvalidOperationException($"Tipo '{type}' não sai pela outbox do Normalizer."),
    };

    private static IdentityOutboxMessage Read(NpgsqlDataReader reader)
    {
        using var payload = JsonDocument.Parse(reader.GetString(7));
        var type = reader.GetString(1);
        return new IdentityOutboxMessage(
            reader.GetString(0),
            type,
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            TopicFor(type),
            payload.RootElement.Clone(),
            reader.IsDBNull(8) ? null : reader.GetString(8));
    }
}
