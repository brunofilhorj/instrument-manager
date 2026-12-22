using System.Text.Json;
using System.Text.Json.Serialization;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Admin.Api.EventLog;

/// <summary>
/// Event log persistence (<c>admin_event_log</c>) and the read that merges it with the Registry audit trail,
/// which the Admin.Api already owns. It never reads another host's tables.
/// </summary>
public sealed class EventLogStore(NpgsqlDataSource dataSource, TimeProvider time)
{
    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task RecordAsync(EventEnvelope<object> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO admin_event_log (
                event_id, topic, type, subject, occurred_at, correlation_id, causation_id, payload, recorded_at)
            VALUES (
                @event_id, @topic, @type, @subject, @occurred_at, @correlation_id, @causation_id, @payload, @recorded_at)
            ON CONFLICT (event_id) DO NOTHING
            """);
        command.Parameters.AddWithValue("event_id", envelope.EventId);
        command.Parameters.AddWithValue("topic", EventSchemas.TopicOf(envelope.Type));
        command.Parameters.AddWithValue("type", envelope.Type);
        command.Parameters.AddWithValue("subject", envelope.Subject);
        command.Parameters.AddWithValue("occurred_at", envelope.OccurredAt);
        command.Parameters.AddWithValue("correlation_id", (object?)envelope.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue("causation_id", (object?)envelope.CausationId ?? DBNull.Value);
        command.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb)
        {
            Value = JsonSerializer.Serialize(envelope.Data, envelope.Data.GetType(), PayloadJson),
        });
        command.Parameters.AddWithValue("recorded_at", time.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<EventLogPage> ListAsync(EventLogFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        await using var command = dataSource.CreateCommand(
            """
            SELECT id, origin, type, subject, occurred_at, correlation_id, actor, payload::text
            FROM (
                SELECT event_id AS id, topic AS origin, type, subject, occurred_at, correlation_id,
                       NULL::text AS actor, payload
                FROM admin_event_log
                UNION ALL
                SELECT 'registry:' || lpad(a.audit_id::text, 19, '0'), 'registry', 'registry.' || lower(a.action), i.kind || '/' || i.key,
                       a.recorded_at, NULL, a.actor,
                       jsonb_build_object(
                           'kind', i.kind, 'key', i.key, 'version', v.version, 'fromStatus', a.from_status,
                           'toStatus', a.to_status, 'reason', a.reason, 'effectiveFrom', v.effective_from)
                FROM registry_audit a
                JOIN registry_item i ON i.item_id = a.item_id
                JOIN registry_version v ON v.version_id = a.version_id
            ) e
            WHERE (@origin::text IS NULL OR origin = @origin)
              AND (@type::text IS NULL OR type = @type OR (right(@type, 1) = '.' AND type LIKE @type || '%'))
              AND (@pattern::text IS NULL OR subject ILIKE @pattern OR correlation_id ILIKE @pattern OR payload::text ILIKE @pattern)
              AND (@before_at::timestamptz IS NULL OR (occurred_at, id) < (@before_at, @before_id))
            ORDER BY occurred_at DESC, id DESC
            LIMIT @limit
            """);
        command.Parameters.Add(Text("origin", filter.Origin));
        command.Parameters.Add(Text("type", filter.Type));
        command.Parameters.Add(Text("pattern", string.IsNullOrWhiteSpace(filter.Text) ? null : $"%{EscapeLike(filter.Text.Trim())}%"));
        command.Parameters.Add(new NpgsqlParameter("before_at", NpgsqlDbType.TimestampTz) { Value = (object?)filter.Before?.OccurredAt ?? DBNull.Value });
        command.Parameters.Add(Text("before_id", filter.Before?.Id));
        // Uma linha a mais diz se há outra página.
        command.Parameters.AddWithValue("limit", filter.Limit + 1);

        var items = new List<EventLogEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            items.Add(Read(reader));

        if (items.Count <= filter.Limit)
            return new EventLogPage(items, null);

        items.RemoveAt(items.Count - 1);
        var last = items[^1];
        return new EventLogPage(items, new EventLogCursor(last.OccurredAt, last.Id).Encode());
    }

    /// <summary>Deletes the Kafka entries older than <paramref name="cutoff"/>. The Registry audit is never deleted.</summary>
    public async Task<int> PurgeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("DELETE FROM admin_event_log WHERE occurred_at < @cutoff");
        command.Parameters.AddWithValue("cutoff", cutoff);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlParameter Text(string name, string? value) =>
        new(name, NpgsqlDbType.Text) { Value = string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim() };

    private static string EscapeLike(string text) =>
        text.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);

    private static EventLogEntry Read(NpgsqlDataReader reader)
    {
        using var payload = JsonDocument.Parse(reader.GetString(7));
        return new EventLogEntry(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            payload.RootElement.Clone());
    }
}
