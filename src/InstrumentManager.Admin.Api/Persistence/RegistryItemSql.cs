using InstrumentManager.Admin.Api.Registry;
using Npgsql;

namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>SQL de <c>registry_item</c>. Travar o item serializa a numeração e a ativação das versões dele.</summary>
internal static class RegistryItemSql
{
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

    public static async Task LockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM registry_item WHERE item_id = @itemId FOR UPDATE",
            connection,
            transaction);
        command.Parameters.AddWithValue("itemId", itemId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
