using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Messaging;
using InstrumentManager.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Queues <c>enrichment.received</c> in the <c>normalizer_outbox</c>. The id comes from the batch and the position of
/// the item in it, so a batch that runs again does not queue the item twice.
/// </summary>
public sealed class EnrichmentOutbox(NpgsqlDataSource dataSource, TimeProvider time)
{
    // Changing it changes every id and breaks the deduplication.
    private static readonly Guid Namespace = new("0193f1c4-7a2b-7c35-8e61-4d0b9a7f2e18");

    public async Task EnqueueAsync(string batchId, int position, EnrichmentReceived item, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);
        ArgumentNullException.ThrowIfNull(item);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO normalizer_outbox (
                event_id, type, schema_version, subject, occurred_at, correlation_id, payload, trace_parent)
            VALUES (
                @event_id, @type, @schema_version, @subject, @occurred_at, @correlation_id, @payload, @trace_parent)
            ON CONFLICT (event_id) DO NOTHING
            """,
            connection);
        command.Parameters.AddWithValue("event_id", NameBasedEventId.Create(Namespace, $"{batchId}\n{position}"));
        command.Parameters.AddWithValue("type", EventTypes.EnrichmentReceived);
        command.Parameters.AddWithValue("schema_version", SchemaFiles.LatestOf(EventTypes.EnrichmentReceived).Version);
        command.Parameters.AddWithValue("subject", $"{item.SourceId}:{item.Type}:{item.ItemKey}");
        command.Parameters.AddWithValue("occurred_at", time.GetUtcNow());
        command.Parameters.AddWithValue("correlation_id", batchId);
        command.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(item) });
        command.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
