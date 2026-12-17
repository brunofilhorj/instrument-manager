using InstrumentManager.Admin.Api.Registry;
using Npgsql;

namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>SQL de <c>registry_audit</c>. A trilha só recebe inserções, na mesma transação da mudança.</summary>
internal static class RegistryAuditSql
{
    public static async Task InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid itemId,
        RegistryAuditEntry entry,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO registry_audit (
                item_id, version_id, action, actor, from_status, to_status, reason, recorded_at)
            VALUES (
                @itemId, @versionId, @action, @actor, @fromStatus, @toStatus, @reason, @recordedAt)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("itemId", itemId);
        command.Parameters.AddWithValue("versionId", entry.VersionId);
        command.Parameters.AddWithValue("action", entry.Action.ToString());
        command.Parameters.AddWithValue("actor", entry.Actor);
        command.Parameters.AddWithValue("fromStatus", (object?)entry.FromStatus?.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("toStatus", entry.ToStatus.ToString());
        command.Parameters.AddWithValue("reason", (object?)entry.Reason ?? DBNull.Value);
        command.Parameters.AddWithValue("recordedAt", entry.RecordedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Trilha do item em ordem de gravação.</summary>
    public static async Task<IReadOnlyList<RegistryAuditEntry>> ListAsync(
        NpgsqlConnection connection,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT version_id, action, actor, from_status, to_status, reason, recorded_at
            FROM registry_audit
            WHERE item_id = @itemId
            ORDER BY audit_id
            """,
            connection);
        command.Parameters.AddWithValue("itemId", itemId);

        var entries = new List<RegistryAuditEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            entries.Add(ReadEntry(reader));

        return entries;
    }

    private static RegistryAuditEntry ReadEntry(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            Enum.Parse<RegistryAuditAction>(reader.GetString(1)),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : Enum.Parse<RegistryVersionStatus>(reader.GetString(3)),
            Enum.Parse<RegistryVersionStatus>(reader.GetString(4)),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.GetFieldValue<DateTimeOffset>(6));
}
