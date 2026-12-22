using Npgsql;

namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Aplica o schema de escrita do Master. Exige <c>instrument</c> e <c>security</c> da migração de identidade.
/// </summary>
public static class MasterSchema
{
    public static async Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ApplyAsync(connection, cancellationToken);
    }

    public static async Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SchemaMigrationLock.AcquireAsync(connection, transaction, "master_schema_migrations", cancellationToken);
        await ExecuteAsync(connection, transaction, MasterMigrationV001.Journal, cancellationToken);

        var current = await CurrentVersionAsync(connection, transaction, cancellationToken);
        (int Version, string Name, string Sql)[] migrations =
        [
            (MasterMigrationV001.Version, MasterMigrationV001.Name, MasterMigrationV001.Up),
            (MasterMigrationV002.Version, MasterMigrationV002.Name, MasterMigrationV002.Up),
            (MasterMigrationV003.Version, MasterMigrationV003.Name, MasterMigrationV003.Up),
            (MasterMigrationV004.Version, MasterMigrationV004.Name, MasterMigrationV004.Up),
            (MasterMigrationV005.Version, MasterMigrationV005.Name, MasterMigrationV005.Up),
            (MasterMigrationV006.Version, MasterMigrationV006.Name, MasterMigrationV006.Up),
            (MasterMigrationV007.Version, MasterMigrationV007.Name, MasterMigrationV007.Up),
            (MasterMigrationV008.Version, MasterMigrationV008.Name, MasterMigrationV008.Up),
            (MasterMigrationV009.Version, MasterMigrationV009.Name, MasterMigrationV009.Up),
        ];

        foreach (var migration in migrations)
        {
            if (current >= migration.Version)
                continue;

            await ExecuteAsync(connection, transaction, migration.Sql, cancellationToken);
            await InsertVersionAsync(connection, transaction, migration.Version, migration.Name, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task InsertVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int version,
        string name,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO master_schema_migrations (version, name)
            VALUES (@version, @name)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("version", version);
        command.Parameters.AddWithValue("name", name);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> CurrentVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT COALESCE(MAX(version), 0) FROM master_schema_migrations",
            connection,
            transaction);
        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        return scalar is int version ? version : Convert.ToInt32(scalar);
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
