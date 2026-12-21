using InstrumentManager.Admin.Api.Registry;
using Npgsql;

namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>SQL de <c>registry_item</c>. Travar o item serializa a numeração e a ativação das versões dele.</summary>
internal static class RegistryItemSql
{
    private const string SelectItem =
        """
        SELECT i.item_id, i.kind, i.key, v.version, i.created_at
        FROM registry_item i
        LEFT JOIN registry_version v ON v.item_id = i.item_id AND v.status = 'Active'
        """;

    /// <summary>Cria o item se faltar e devolve o id com a linha travada até o fim da transação.</summary>
    public static async Task<Guid> LockOrCreateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RegistryItemKind kind,
        string key,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await InsertIfMissingAsync(connection, transaction, kind, key, now, cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT item_id FROM registry_item WHERE kind = @kind AND key = @key FOR UPDATE",
            connection,
            transaction);
        command.Parameters.AddWithValue("kind", kind.ToString());
        command.Parameters.AddWithValue("key", key);
        return (Guid)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Cria o item e devolve o id; <c>null</c> quando ele já existia.</summary>
    public static async Task<Guid?> InsertIfMissingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RegistryItemKind kind,
        string key,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO registry_item (item_id, kind, key, created_at)
            VALUES (@itemId, @kind, @key, @now)
            ON CONFLICT (kind, key) DO NOTHING
            RETURNING item_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("itemId", Guid.CreateVersion7());
        command.Parameters.AddWithValue("kind", kind.ToString());
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("now", now);
        return await command.ExecuteScalarAsync(cancellationToken) as Guid?;
    }

    /// <summary>Trava o item da versão. Versão inexistente não trava nada.</summary>
    public static async Task LockByVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid versionId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT 1
            FROM registry_item
            WHERE item_id = (SELECT item_id FROM registry_version WHERE version_id = @versionId)
            FOR UPDATE
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("versionId", versionId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<IReadOnlyList<RegistryItem>> ListAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"{SelectItem} ORDER BY i.kind, i.key", connection);
        return await ReadAllAsync(command, cancellationToken);
    }

    public static async Task<RegistryItem?> FindAsync(
        NpgsqlConnection connection,
        RegistryItemKind kind,
        string key,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"{SelectItem} WHERE i.kind = @kind AND i.key = @key", connection);
        command.Parameters.AddWithValue("kind", kind.ToString());
        command.Parameters.AddWithValue("key", key);
        return (await ReadAllAsync(command, cancellationToken)).SingleOrDefault();
    }

    private static async Task<IReadOnlyList<RegistryItem>> ReadAllAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var items = new List<RegistryItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new RegistryItem(
                reader.GetGuid(0),
                Enum.Parse<RegistryItemKind>(reader.GetString(1)),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3),
                reader.GetFieldValue<DateTimeOffset>(4)));
        }

        return items;
    }
}
