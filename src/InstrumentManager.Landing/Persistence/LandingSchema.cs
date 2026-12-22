using Npgsql;

namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Migrações do Landing. O diário é próprio para não avançar o MAX(version)
/// de schema_migrations e pular as migrações de identidade.
/// </summary>
public static class LandingSchema
{
    public const int CurrentVersion = LandingMigrationV003.Version;
    public const string JournalTable = "landing_schema_migrations";

    public static async Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ApplyAsync(connection, cancellationToken);
    }

    public static async Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SchemaMigrationLock.AcquireAsync(connection, transaction, JournalTable, cancellationToken);
        await ExecuteAsync(connection, transaction, LandingMigrationV001.Journal, cancellationToken);

        var current = await CurrentVersionAsync(connection, transaction, cancellationToken);
        (int Version, string Name, string Sql)[] migrations =
        [
            (LandingMigrationV001.Version, LandingMigrationV001.Name, LandingMigrationV001.Up),
            (LandingMigrationV002.Version, LandingMigrationV002.Name, LandingMigrationV002.Up),
            (LandingMigrationV003.Version, LandingMigrationV003.Name, LandingMigrationV003.Up),
        ];

        foreach (var migration in migrations)
        {
            if (current >= migration.Version)
                continue;

            await ExecuteAsync(connection, transaction, migration.Sql, cancellationToken);
            await InsertVersionAsync(
                connection,
                transaction,
                migration.Version,
                migration.Name,
                cancellationToken);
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
            INSERT INTO landing_schema_migrations (version, name)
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
            "SELECT COALESCE(MAX(version), 0) FROM landing_schema_migrations",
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
