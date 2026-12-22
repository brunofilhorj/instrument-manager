using Npgsql;

namespace InstrumentManager.Quality.Persistence;

/// <summary>
/// Aplica as migrações do Quality em ordem, numa transação, registrando cada versão em
/// <c>quality_schema_migrations</c>. Rodar de novo não faz nada.
/// </summary>
public static class QualitySchema
{
    private static readonly (int Version, string Name, string Sql)[] Migrations =
    [
        (QualityMigrationV001.Version, QualityMigrationV001.Name, QualityMigrationV001.Up),
        (QualityMigrationV002.Version, QualityMigrationV002.Name, QualityMigrationV002.Up),
        (QualityMigrationV003.Version, QualityMigrationV003.Name, QualityMigrationV003.Up),
    ];

    public static async Task ApplyAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(connection, transaction, QualityMigrationV001.Journal, cancellationToken);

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
            "SELECT COALESCE(MAX(version), 0) FROM quality_schema_migrations",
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
            "INSERT INTO quality_schema_migrations (version, name) VALUES (@version, @name)",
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
