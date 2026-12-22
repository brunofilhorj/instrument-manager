using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Enrichment;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Enrichment.Pipeline;
using InstrumentManager.Sdk.Enrichers;
using InstrumentManager.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Enrichment.Persistence;

/// <summary>SQL of <c>enrichment_item</c>. Everything runs in the transaction that holds the lock of the key.</summary>
internal static class ItemSql
{
    private const string Columns =
        """
        item_id, source_id, type, schema_version, item_key, operation, item_references::text, observed_at, payload::text,
        received_at, content_hash, mode, state, validity, expected_action, reasons, approval, policy_version, batch_id,
        cause_event_id, version, decided_by, decided_at
        """;

    /// <summary>Items of the same key are handled one at a time, also between replicas.</summary>
    public static async Task LockKeyAsync(NpgsqlTransaction transaction, string key, CancellationToken cancellationToken)
    {
        await using var command = Command(transaction, "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))");
        command.Parameters.AddWithValue("key", "enrichment\n" + key);
        await command.ExecuteScalarAsync(cancellationToken);
    }

    /// <summary>False when the event was already handled.</summary>
    public static async Task<bool> TryBeginAsync(
        NpgsqlTransaction transaction, string eventId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            "INSERT INTO enrichment_consumed_event (event_id, consumed_at) VALUES (@event_id, @now) ON CONFLICT (event_id) DO NOTHING");
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.AddWithValue("now", now);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public static async Task<KeyHistory> HistoryAsync(
        NpgsqlTransaction transaction, EnrichmentItem item, CancellationToken cancellationToken) =>
        new(
            await LatestAsync(transaction, item, EnrichmentState.Applied, cancellationToken),
            await LatestAsync(transaction, item, EnrichmentState.PendingApproval, cancellationToken),
            await LatestAsync(transaction, item, EnrichmentState.Declined, cancellationToken));

    public static async Task<StoredItem?> LatestAsync(
        NpgsqlTransaction transaction, EnrichmentItem item, EnrichmentState state, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            $"""
            SELECT {Columns}
            FROM enrichment_item
            WHERE source_id = @source_id AND type = @type AND item_key = @item_key AND state = @state
            ORDER BY {(state is EnrichmentState.Declined ? "decided_at DESC" : "observed_at DESC, version DESC, received_at DESC")}
            LIMIT 1
            """);
        BindKey(command, item);
        command.Parameters.AddWithValue("state", state.ToString());
        return (await ReadAsync(command, cancellationToken)).FirstOrDefault();
    }

    public static async Task<StoredItem?> FindAsync(
        NpgsqlTransaction transaction, Guid itemId, CancellationToken cancellationToken)
    {
        await using var command = Command(transaction, $"SELECT {Columns} FROM enrichment_item WHERE item_id = @item_id");
        command.Parameters.AddWithValue("item_id", itemId);
        return (await ReadAsync(command, cancellationToken)).FirstOrDefault();
    }

    /// <summary>Whether this very observation of a series was already received.</summary>
    public static async Task<bool> ObservationExistsAsync(
        NpgsqlTransaction transaction, EnrichmentItem item, string contentHash, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            """
            SELECT EXISTS (
                SELECT 1 FROM enrichment_item
                WHERE source_id = @source_id AND type = @type AND item_key = @item_key
                  AND content_hash = @content_hash AND observed_at = @observed_at)
            """);
        BindKey(command, item);
        command.Parameters.AddWithValue("content_hash", contentHash);
        command.Parameters.AddWithValue("observed_at", item.ObservedAt);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    /// <summary>Observations of a series that wait for the decision about the pending one, oldest first.</summary>
    public static async Task<IReadOnlyList<StoredItem>> GroupedAsync(
        NpgsqlTransaction transaction, EnrichmentItem item, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            $"""
            SELECT {Columns}
            FROM enrichment_item
            WHERE source_id = @source_id AND type = @type AND item_key = @item_key AND state = 'Received'
            ORDER BY observed_at, item_id
            """);
        BindKey(command, item);
        return await ReadAsync(command, cancellationToken);
    }

    public static async Task<long> CountGroupedAsync(
        NpgsqlTransaction transaction, EnrichmentItem item, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            """
            SELECT count(*) FROM enrichment_item
            WHERE source_id = @source_id AND type = @type AND item_key = @item_key AND state = 'Received'
            """);
        BindKey(command, item);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public static async Task<IReadOnlyList<StoredItem>> DeclinedSinceAsync(
        NpgsqlTransaction transaction, EnrichmentItem item, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            $"""
            SELECT {Columns}
            FROM enrichment_item
            WHERE source_id = @source_id AND type = @type AND item_key = @item_key AND state = 'Declined'
              AND decided_at > @since
            ORDER BY decided_at DESC
            """);
        BindKey(command, item);
        command.Parameters.AddWithValue("since", since);
        return await ReadAsync(command, cancellationToken);
    }

    public static async Task<long> NextVersionAsync(
        NpgsqlTransaction transaction, EnrichmentItem item, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            "SELECT COALESCE(max(version), 0) + 1 FROM enrichment_item WHERE source_id = @source_id AND type = @type AND item_key = @item_key");
        BindKey(command, item);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public static async Task InsertAsync(
        NpgsqlTransaction transaction, StoredItem stored, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            """
            INSERT INTO enrichment_item (
                item_id, source_id, type, schema_version, item_key, operation, item_references, observed_at, payload,
                received_at, content_hash, mode, state, validity, expected_action, reasons, approval, policy_version,
                batch_id, cause_event_id, version, decided_by, decided_at, trace_parent, updated_at)
            VALUES (
                @item_id, @source_id, @type, @schema_version, @item_key, @operation, @item_references, @observed_at, @payload,
                @received_at, @content_hash, @mode, @state, @validity, @expected_action, @reasons, @approval, @policy_version,
                @batch_id, @cause_event_id, @version, @decided_by, @decided_at, @trace_parent, @now)
            """);
        var item = stored.Item;
        BindKey(command, item);
        command.Parameters.AddWithValue("item_id", item.ItemId);
        command.Parameters.AddWithValue("schema_version", item.SchemaVersion);
        command.Parameters.AddWithValue("operation", item.Operation.ToString());
        command.Parameters.Add(Json("item_references", JsonSerializer.Serialize(item.References)));
        command.Parameters.AddWithValue("observed_at", item.ObservedAt);
        command.Parameters.Add(Json("payload", PayloadText(item)));
        command.Parameters.AddWithValue("received_at", item.ReceivedAt);
        command.Parameters.AddWithValue("content_hash", stored.ContentHash);
        command.Parameters.AddWithValue("mode", stored.Mode.ToString());
        command.Parameters.AddWithValue("state", stored.State.ToString());
        command.Parameters.AddWithValue("validity", stored.Validity.ToString());
        command.Parameters.AddWithValue("expected_action", stored.Expected.ToString());
        command.Parameters.AddWithValue("reasons", stored.Reasons.ToArray());
        command.Parameters.AddWithValue("approval", stored.Approval.ToString());
        command.Parameters.AddWithValue("policy_version", (object?)stored.PolicyVersion ?? DBNull.Value);
        command.Parameters.AddWithValue("batch_id", (object?)stored.BatchId ?? DBNull.Value);
        command.Parameters.AddWithValue("cause_event_id", stored.CauseEventId);
        command.Parameters.AddWithValue("version", (object?)stored.Version ?? DBNull.Value);
        command.Parameters.AddWithValue("decided_by", (object?)stored.DecidedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("decided_at", (object?)stored.DecidedAt ?? DBNull.Value);
        command.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
        command.Parameters.AddWithValue("now", now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Writes the state of an item that already exists, with everything that led to it.</summary>
    public static async Task MoveAsync(
        NpgsqlTransaction transaction, StoredItem from, StoredItem to, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!EnrichmentStates.CanMove(from.State, to.State))
            throw new InvalidOperationException($"Item {from.Item.ItemId} cannot go from {from.State} to {to.State}.");

        await using var command = Command(
            transaction,
            """
            UPDATE enrichment_item
            SET state = @state, validity = @validity, expected_action = @expected_action, reasons = @reasons,
                approval = @approval, policy_version = @policy_version, version = @version, decided_by = @decided_by,
                decided_at = @decided_at, updated_at = @now
            WHERE item_id = @item_id
            """);
        command.Parameters.AddWithValue("item_id", to.Item.ItemId);
        command.Parameters.AddWithValue("validity", to.Validity.ToString());
        command.Parameters.AddWithValue("expected_action", to.Expected.ToString());
        command.Parameters.AddWithValue("approval", to.Approval.ToString());
        command.Parameters.AddWithValue("policy_version", (object?)to.PolicyVersion ?? DBNull.Value);
        command.Parameters.AddWithValue("state", to.State.ToString());
        command.Parameters.AddWithValue("reasons", to.Reasons.ToArray());
        command.Parameters.AddWithValue("version", (object?)to.Version ?? DBNull.Value);
        command.Parameters.AddWithValue("decided_by", (object?)to.DecidedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("decided_at", (object?)to.DecidedAt ?? DBNull.Value);
        command.Parameters.AddWithValue("now", now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The source said the same again: the date moves on, never back.</summary>
    public static async Task RenewAsync(
        NpgsqlTransaction transaction, StoredItem stored, DateTimeOffset observedAt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = Command(
            transaction,
            """
            WITH renewed AS (
                UPDATE enrichment_item
                SET observed_at = greatest(observed_at, @observed_at), updated_at = @now
                WHERE item_id = @item_id)
            UPDATE enrichment_read
            SET observed_at = greatest(observed_at, @observed_at), updated_at = @now
            WHERE item_id = @item_id
            """);
        command.Parameters.AddWithValue("item_id", stored.Item.ItemId);
        command.Parameters.AddWithValue("observed_at", observedAt);
        command.Parameters.AddWithValue("now", now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static string? PayloadText(EnrichmentItem item) =>
        item.Payload.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : item.Payload.GetRawText();

    public static void BindKey(NpgsqlCommand command, EnrichmentItem item)
    {
        command.Parameters.AddWithValue("source_id", item.SourceId);
        command.Parameters.AddWithValue("type", item.Type);
        command.Parameters.AddWithValue("item_key", item.ItemKey);
    }

    public static NpgsqlCommand Command(NpgsqlTransaction transaction, string sql) => new(sql, transaction.Connection, transaction);

    public static NpgsqlParameter Json(string name, string? json) =>
        new(name, NpgsqlDbType.Jsonb) { Value = (object?)json ?? DBNull.Value };

    private static async Task<IReadOnlyList<StoredItem>> ReadAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var items = new List<StoredItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new StoredItem(
                new EnrichmentItem(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt32(3),
                    reader.GetString(4),
                    Enum.Parse<EnrichmentOperation>(reader.GetString(5)),
                    JsonSerializer.Deserialize<ResolvedReference[]>(reader.GetString(6))!,
                    reader.GetFieldValue<DateTimeOffset>(7),
                    JsonSerializer.Deserialize<JsonElement>(reader.IsDBNull(8) ? "null" : reader.GetString(8)),
                    reader.GetFieldValue<DateTimeOffset>(9)),
                reader.GetString(10),
                Enum.Parse<SourceMode>(reader.GetString(11)),
                Enum.Parse<EnrichmentState>(reader.GetString(12)),
                Enum.Parse<EnrichmentValidity>(reader.GetString(13)),
                Enum.Parse<EnrichmentAction>(reader.GetString(14)),
                reader.GetFieldValue<string[]>(15),
                Enum.Parse<ApprovalMode>(reader.GetString(16)),
                reader.IsDBNull(17) ? null : reader.GetInt32(17),
                reader.IsDBNull(18) ? null : reader.GetString(18),
                reader.GetString(19),
                reader.IsDBNull(20) ? null : reader.GetInt64(20),
                reader.IsDBNull(21) ? null : reader.GetString(21),
                reader.IsDBNull(22) ? null : reader.GetFieldValue<DateTimeOffset>(22)));
        }

        return items;
    }
}
