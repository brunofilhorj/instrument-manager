using Npgsql;

namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>
/// Aplica as migrações do Admin.Api em ordem, numa transação, registrando cada versão em
/// <c>admin_schema_migrations</c>. Rodar de novo não faz nada.
/// </summary>
public static class AdminSchema
{
    private static readonly (int Version, string Name, string Sql)[] Migrations =
    [
        (AdminMigrationV001.Version, AdminMigrationV001.Name, AdminMigrationV001.Up),
        (AdminMigrationV002.Version, AdminMigrationV002.Name, AdminMigrationV002.Up),
        (AdminMigrationV003.Version, AdminMigrationV003.Name, AdminMigrationV003.Up),
    ];

    public static async Task ApplyAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(connection, transaction, AdminMigrationV001.Journal, cancellationToken);

        var current = await CurrentVersionAsync(connection, transaction, cancellationToken);
        foreach (var migration in Migrations.Where(migration => migration.Version > current))
        {
            await ExecuteAsync(connection, transaction, migration.Sql, cancellationToken);
            await InsertVersionAsync(connection, transaction, migration.Version, migration.Name, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<int> CurrentVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT COALESCE(MAX(version), 0) FROM admin_schema_migrations",
            connection,
            transaction);
        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(scalar);
    }

    private static async Task InsertVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int version,
        string name,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO admin_schema_migrations (version, name) VALUES (@version, @name)",
            connection,
            transaction);
        command.Parameters.AddWithValue("version", version);
        command.Parameters.AddWithValue("name", name);
        await command.ExecuteNonQueryAsync(cancellationToken);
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
