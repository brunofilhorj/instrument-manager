using InstrumentManager.Admin.Api.Registry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>SQL de <c>registry_version</c>. As regras de transição ficam em <see cref="RegistryWorkflow"/>.</summary>
internal static class RegistryVersionSql
{
    private const string SelectVersion =
        """
        SELECT v.version_id, v.item_id, i.kind, i.key, v.version, v.status, v.content::text,
               v.author, v.reason, v.approver, v.review_reason, v.effective_from, v.created_at
        FROM registry_version v
        JOIN registry_item i ON i.item_id = v.item_id
        """;

    public static async Task<RegistryVersion?> LockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid versionId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"{SelectVersion} WHERE v.version_id = @versionId FOR UPDATE OF v",
            connection,
            transaction);
        command.Parameters.AddWithValue("versionId", versionId);
        return await ReadSingleAsync(command, cancellationToken);
    }

    public static async Task<RegistryVersion?> FindAsync(
        NpgsqlConnection connection,
        Guid versionId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"{SelectVersion} WHERE v.version_id = @versionId", connection);
        command.Parameters.AddWithValue("versionId", versionId);
        return await ReadSingleAsync(command, cancellationToken);
    }

    public static async Task<RegistryVersion?> FindActiveAsync(
        NpgsqlConnection connection,
        RegistryItemKind kind,
        string key,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"{SelectVersion} WHERE i.kind = @kind AND i.key = @key AND v.status = 'Active'",
            connection);
        command.Parameters.AddWithValue("kind", kind.ToString());
        command.Parameters.AddWithValue("key", key);
        return await ReadSingleAsync(command, cancellationToken);
    }

    /// <summary>Versões do item, da mais antiga para a mais nova.</summary>
    public static async Task<IReadOnlyList<RegistryVersion>> ListByItemAsync(
        NpgsqlConnection connection,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"{SelectVersion} WHERE v.item_id = @itemId ORDER BY v.version", connection);
        command.Parameters.AddWithValue("itemId", itemId);
        return await ReadAllAsync(command, cancellationToken);
    }

    /// <summary>Ids das versões aprovadas cuja vigência já chegou, na ordem da vigência.</summary>
    public static async Task<IReadOnlyList<Guid>> ListDueIdsAsync(
        NpgsqlConnection connection,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT version_id
            FROM registry_version
            WHERE status = 'Approved' AND effective_from <= @now
            ORDER BY effective_from, version_id
            """,
            connection);
        command.Parameters.AddWithValue("now", now);

        var due = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            due.Add(reader.GetGuid(0));

        return due;
    }

    public static async Task<int> NextNumberAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT COALESCE(MAX(version), 0) + 1 FROM registry_version WHERE item_id = @itemId",
            connection,
            transaction);
        command.Parameters.AddWithValue("itemId", itemId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    /// <summary>Grava a versão; <paramref name="activatedAt"/> só é informado quando ela já nasce Active (carga inicial).</summary>
    public static async Task InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RegistryVersion version,
        DateTimeOffset? activatedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO registry_version (
                version_id, item_id, version, content, status, author, reason, effective_from, created_at, activated_at)
            VALUES (
                @versionId, @itemId, @number, @content, @status, @author, @reason, @effectiveFrom, @createdAt, @activatedAt)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("versionId", version.VersionId);
        command.Parameters.AddWithValue("itemId", version.ItemId);
        command.Parameters.AddWithValue("number", version.Number);
        command.Parameters.AddWithValue("content", NpgsqlDbType.Jsonb, version.Content);
        command.Parameters.AddWithValue("status", version.Status.ToString());
        command.Parameters.AddWithValue("author", version.Author);
        command.Parameters.AddWithValue("reason", version.Reason);
        command.Parameters.AddWithValue("effectiveFrom", NpgsqlDbType.TimestampTz, (object?)version.EffectiveFrom ?? DBNull.Value);
        command.Parameters.AddWithValue("createdAt", version.CreatedAt);
        command.Parameters.AddWithValue("activatedAt", NpgsqlDbType.TimestampTz, (object?)activatedAt ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task MarkSubmittedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid versionId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE registry_version SET status = 'PendingApproval' WHERE version_id = @versionId",
            connection,
            transaction);
        command.Parameters.AddWithValue("versionId", versionId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Grava a revisão (aprovação ou rejeição) com o revisor, o motivo e quando.</summary>
    public static async Task MarkReviewedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RegistryVersion reviewed,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE registry_version
            SET status = @status, approver = @approver, review_reason = @reviewReason, reviewed_at = @now
            WHERE version_id = @versionId
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("versionId", reviewed.VersionId);
        command.Parameters.AddWithValue("status", reviewed.Status.ToString());
        command.Parameters.AddWithValue("approver", (object?)reviewed.Approver ?? DBNull.Value);
        command.Parameters.AddWithValue("reviewReason", (object?)reviewed.ReviewReason ?? DBNull.Value);
        command.Parameters.AddWithValue("now", now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task MarkActiveAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid versionId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE registry_version SET status = 'Active', activated_at = @now WHERE version_id = @versionId",
            connection,
            transaction);
        command.Parameters.AddWithValue("versionId", versionId);
        command.Parameters.AddWithValue("now", now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Passa a versão Active do item, se houver, para Superseded e devolve o id dela.</summary>
    public static async Task<Guid?> SupersedeActiveAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid itemId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE registry_version
            SET status = 'Superseded', superseded_at = @now
            WHERE item_id = @itemId AND status = 'Active'
            RETURNING version_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("itemId", itemId);
        command.Parameters.AddWithValue("now", now);
        return await command.ExecuteScalarAsync(cancellationToken) as Guid?;
    }

    /// <summary>Cancela as aprovadas de número menor que ainda esperavam a vigência e devolve quais foram.</summary>
    public static async Task<IReadOnlyList<Guid>> SupersedeScheduledBeforeAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid itemId,
        int number,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE registry_version
            SET status = 'Superseded', superseded_at = @now
            WHERE item_id = @itemId AND status = 'Approved' AND version < @number
            RETURNING version_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("itemId", itemId);
        command.Parameters.AddWithValue("number", number);
        command.Parameters.AddWithValue("now", now);

        var superseded = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            superseded.Add(reader.GetGuid(0));

        return superseded;
    }

    private static async Task<RegistryVersion?> ReadSingleAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadVersion(reader) : null;
    }

    private static async Task<IReadOnlyList<RegistryVersion>> ReadAllAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var versions = new List<RegistryVersion>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            versions.Add(ReadVersion(reader));

        return versions;
    }

    private static RegistryVersion ReadVersion(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.GetGuid(1),
            Enum.Parse<RegistryItemKind>(reader.GetString(2)),
            reader.GetString(3),
            reader.GetInt32(4),
            Enum.Parse<RegistryVersionStatus>(reader.GetString(5)),
            reader.GetString(6),
            reader.GetString(7),
            reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.IsDBNull(11) ? null : reader.GetFieldValue<DateTimeOffset>(11),
            reader.GetFieldValue<DateTimeOffset>(12));
}
