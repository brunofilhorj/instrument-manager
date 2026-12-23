using System.Data.Common;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Sdk.Enrichers;
using InstrumentManager.Telemetry;
using Npgsql;

namespace InstrumentManager.Enrichment.Persistence;

/// <param name="version">Version the item gets when it is applied.</param>
internal sealed class EnrichmentTransaction(
    NpgsqlTransaction transaction,
    long version,
    string? correlationId,
    string causationId,
    DateTimeOffset now) : IEnrichmentTransaction
{
    public DbConnection Connection => transaction.Connection!;

    public DbTransaction Transaction => transaction;

    public async Task StoreFacetAsync(EnrichmentItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (await IsOutdatedAsync(item, cancellationToken))
            return;

        // An item may drop instruments, so what it had before goes away first.
        await using (var delete = ItemSql.Command(
            transaction,
            "DELETE FROM enrichment_read WHERE source_id = @source_id AND type = @type AND item_key = @item_key"))
        {
            ItemSql.BindKey(delete, item);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        if (item.Operation is EnrichmentOperation.Close || item.InstrumentIds.Count == 0)
            return;

        await using var insert = ItemSql.Command(
            transaction,
            """
            INSERT INTO enrichment_read (
                instrument_id, type, source_id, item_key, item_id, schema_version, payload, observed_at, version, updated_at)
            SELECT instrument_id, @type, @source_id, @item_key, @item_id, @schema_version, @payload, @observed_at, @version, @now
            FROM unnest(@instrument_ids) AS instrument_id
            """);
        ItemSql.BindKey(insert, item);
        insert.Parameters.AddWithValue("instrument_ids", item.InstrumentIds.ToArray());
        insert.Parameters.AddWithValue("item_id", item.ItemId);
        insert.Parameters.AddWithValue("schema_version", item.SchemaVersion);
        insert.Parameters.Add(ItemSql.Json("payload", ItemSql.PayloadText(item)));
        insert.Parameters.AddWithValue("observed_at", item.ObservedAt);
        insert.Parameters.AddWithValue("version", version);
        insert.Parameters.AddWithValue("now", now);
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task EnqueueAsync<T>(
        string eventType,
        string subject,
        T payload,
        CancellationToken cancellationToken,
        string? eventId = null)
    {
        await using var command = ItemSql.Command(
            transaction,
            """
            INSERT INTO enrichment_outbox (
                event_id, type, schema_version, subject, occurred_at, correlation_id, causation_id, payload, trace_parent)
            VALUES (
                @event_id, @type, @schema_version, @subject, @now, @correlation_id, @causation_id, @payload, @trace_parent)
            ON CONFLICT (event_id) DO NOTHING
            """);
        command.Parameters.AddWithValue("event_id", eventId ?? Guid.CreateVersion7().ToString());
        command.Parameters.AddWithValue("type", eventType);
        command.Parameters.AddWithValue("schema_version", SchemaFiles.LatestOf(eventType).Version);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("correlation_id", (object?)correlationId ?? DBNull.Value);
        command.Parameters.AddWithValue("causation_id", causationId);
        command.Parameters.Add(ItemSql.Json("payload", JsonSerializer.Serialize(payload)));
        command.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>A series takes observations in any order, but the read side keeps the newest one.</summary>
    private async Task<bool> IsOutdatedAsync(EnrichmentItem item, CancellationToken cancellationToken)
    {
        await using var command = ItemSql.Command(
            transaction,
            """
            SELECT EXISTS (
                SELECT 1 FROM enrichment_item
                WHERE source_id = @source_id AND type = @type AND item_key = @item_key AND state = 'Applied'
                  AND item_id <> @item_id AND observed_at > @observed_at)
            """);
        ItemSql.BindKey(command, item);
        command.Parameters.AddWithValue("item_id", item.ItemId);
        command.Parameters.AddWithValue("observed_at", item.ObservedAt);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }
}
