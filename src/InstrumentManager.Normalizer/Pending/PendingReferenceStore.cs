using System.Text.Json;
using System.Text.Json.Serialization;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Outbox;
using InstrumentManager.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Normalizer.Pending;

/// <summary>
/// Items waiting for an instrument, in <c>pending_references</c>. A new item of the same key takes the place of the
/// old one but keeps its deadline, so that a source that sends every day does not postpone it forever.
/// </summary>
public sealed class PendingReferenceStore(NpgsqlDataSource dataSource, TimeProvider time)
{
    public const int BatchSize = 100;

    internal static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public async Task HoldAsync(SourceProfile source, PendingItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(item);

        var now = time.GetUtcNow();
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO pending_references (
                pending_id, source_system, item_type, item_key, kind, identifiers, alias_keys, payload, required,
                observed_at, recorded_at, expires_at, trace_parent)
            VALUES (
                @pending_id, @source_system, @item_type, @item_key, @kind, @identifiers, @alias_keys, @payload, @required,
                @observed_at, @now, @expires_at, @trace_parent)
            ON CONFLICT (source_system, item_type, item_key) DO UPDATE
            SET pending_id = excluded.pending_id,
                kind = excluded.kind,
                identifiers = excluded.identifiers,
                alias_keys = excluded.alias_keys,
                payload = excluded.payload,
                required = excluded.required,
                observed_at = excluded.observed_at,
                trace_parent = excluded.trace_parent
            WHERE excluded.observed_at >= pending_references.observed_at
            """);
        BindKey(command, item.Key);
        command.Parameters.AddWithValue("pending_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("kind", (object?)item.Kind?.ToString() ?? DBNull.Value);
        command.Parameters.Add(new NpgsqlParameter("identifiers", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(item.Missing, Json) });
        command.Parameters.Add(new NpgsqlParameter("alias_keys", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = item.Missing.Select(identifier => PendingAliasKey.Of(identifier, source.SourceId)).Distinct().ToArray(),
        });
        command.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb)
        {
            Value = JsonSerializer.Serialize(item.Payload, item.Payload.GetType(), Json),
        });
        command.Parameters.AddWithValue("required", item.Required);
        command.Parameters.AddWithValue("observed_at", item.ObservedAt);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("expires_at", source.PendingDeadline(now));
        command.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>How much waits, by source and type.</summary>
    public async Task<IReadOnlyList<Backlog>> BacklogAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT source_system, item_type, count(*), min(recorded_at) FROM pending_references GROUP BY source_system, item_type");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var now = time.GetUtcNow();
        var backlog = new List<Backlog>();
        while (await reader.ReadAsync(cancellationToken))
            backlog.Add(new Backlog(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), now - reader.GetFieldValue<DateTimeOffset>(3)));
        return backlog;
    }

    /// <summary>Drops what waited for the key, unless it is newer than the item that has just gone on.</summary>
    public Task ReleaseAsync(PendingKey key, DateTimeOffset observedAt, CancellationToken cancellationToken) =>
        DeleteAsync(
            key,
            "source_system = @source_system AND item_type = @item_type AND item_key = @item_key AND observed_at <= @observed_at",
            command =>
            {
                BindKey(command, key);
                command.Parameters.AddWithValue("observed_at", observedAt);
            },
            cancellationToken);

    /// <summary>The item is settled. A newer one that took its place in the meantime stays.</summary>
    public Task RemoveAsync(PendingReference pending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        return DeleteAsync(
            pending.Key,
            "pending_id = @pending_id",
            command => command.Parameters.AddWithValue("pending_id", pending.PendingId),
            cancellationToken);
    }

    /// <summary>
    /// Items cited by a new alias, and items past the deadline. The second group is a last try before the issue, in
    /// case the alias came while the item was being stored.
    /// </summary>
    public async Task<IReadOnlyList<PendingReference>> DueAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT pending_id, source_system, item_type, item_key, identifiers::text, required, kind, payload::text,
                   recorded_at, expires_at, marks, trace_parent
            FROM pending_references
            WHERE marks > checked_marks OR (expired_at IS NULL AND expires_at <= @now)
            ORDER BY recorded_at, pending_id
            LIMIT {BatchSize}
            """);
        command.Parameters.AddWithValue("now", time.GetUtcNow());

        var due = new List<PendingReference>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            due.Add(new PendingReference(
                reader.GetGuid(0),
                new PendingKey(reader.GetString(1), reader.GetString(2), reader.GetString(3)),
                JsonSerializer.Deserialize<NormalizedIdentifier[]>(reader.GetString(4), Json)!,
                reader.GetBoolean(5),
                reader.IsDBNull(6) ? null : Enum.Parse<InstrumentKind>(reader.GetString(6)),
                reader.GetString(7),
                reader.GetFieldValue<DateTimeOffset>(8),
                reader.GetFieldValue<DateTimeOffset>(9),
                reader.GetInt64(10),
                reader.IsDBNull(11) ? null : reader.GetString(11)));
        }

        return due;
    }

    /// <summary>
    /// The instrument is still missing. Past the deadline, a required reference opens an issue and keeps waiting; an
    /// optional one is dropped, because its item already went on.
    /// </summary>
    /// <returns>True when the deadline of the item has just passed.</returns>
    public async Task<bool> KeepWaitingAsync(PendingReference pending, Criticality? criticality, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);

        var now = time.GetUtcNow();
        if (pending.ExpiresAt > now)
        {
            await using var check = dataSource.CreateCommand(
                "UPDATE pending_references SET checked_marks = @marks WHERE pending_id = @pending_id");
            check.Parameters.AddWithValue("marks", pending.Marks);
            check.Parameters.AddWithValue("pending_id", pending.PendingId);
            await check.ExecuteNonQueryAsync(cancellationToken);
            return false;
        }

        if (!pending.Required)
        {
            await RemoveAsync(pending, cancellationToken);
            return true;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        bool expiredNow;
        await using (var expire = new NpgsqlCommand(
            """
            UPDATE pending_references new
            SET checked_marks = @marks, expired_at = COALESCE(old.expired_at, @now)
            FROM (SELECT pending_id, expired_at FROM pending_references WHERE pending_id = @pending_id FOR UPDATE) old
            WHERE new.pending_id = old.pending_id
            RETURNING old.expired_at IS NULL
            """,
            connection,
            transaction))
        {
            expire.Parameters.AddWithValue("marks", pending.Marks);
            expire.Parameters.AddWithValue("now", now);
            expire.Parameters.AddWithValue("pending_id", pending.PendingId);
            expiredNow = await expire.ExecuteScalarAsync(cancellationToken) is true;
        }

        if (expiredNow)
        {
            await IdentityOutboxSql.InsertAsync(
                connection, transaction, EventTypes.DqConflictDetected, pending.Key.ToString(), now, null,
                ConflictOf(pending, criticality), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return expiredNow;
    }

    private async Task DeleteAsync(
        PendingKey key,
        string where,
        Action<NpgsqlCommand> bind,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        bool hadIssue;
        await using (var command = new NpgsqlCommand(
            $"DELETE FROM pending_references WHERE {where} RETURNING expired_at IS NOT NULL", connection, transaction))
        {
            bind(command);
            hadIssue = await command.ExecuteScalarAsync(cancellationToken) is true;
        }

        if (hadIssue)
        {
            await IdentityOutboxSql.InsertAsync(
                connection,
                transaction,
                EventTypes.DqConflictCleared,
                key.ToString(),
                time.GetUtcNow(),
                null,
                new DqConflictCleared(
                    key.ToString(),
                    DqConflictDetected.PendingReferencePath,
                    DqCategory.PendingReference,
                    "O item deixou de esperar o instrumento."),
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static DqConflictDetected ConflictOf(PendingReference pending, Criticality? criticality) =>
        new(
            pending.Key.ToString(),
            DqConflictDetected.PendingReferencePath,
            pending.Missing
                .Select(identifier => new DisputedClaim(
                    $"{identifier.Type}:{identifier.Value}",
                    pending.Key.SourceId,
                    JsonSerializer.SerializeToElement(identifier.Value)))
                .ToArray(),
            $"O instrumento citado pela fonte não apareceu no cadastro no prazo: {string.Join(", ", pending.Missing.Select(identifier => $"{identifier.Type} {identifier.Value}"))}.",
            DqCategory.PendingReference,
            criticality,
            pending.Kind?.ToString());

    private static void BindKey(NpgsqlCommand command, PendingKey key)
    {
        command.Parameters.AddWithValue("source_system", key.SourceId);
        command.Parameters.AddWithValue("item_type", key.ItemType);
        command.Parameters.AddWithValue("item_key", key.ItemKey);
    }
}
