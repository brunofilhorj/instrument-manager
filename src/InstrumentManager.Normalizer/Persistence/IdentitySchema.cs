using Npgsql;

namespace InstrumentManager.Normalizer.Persistence;

public static class IdentitySchema
{
    public const string GlobalActiveIndex = "ux_instrument_aliases_global_active";
    public const string SourceActiveIndex = "ux_instrument_aliases_source_active";
    public const int CurrentVersion = IdentityMigrationV005.Version;

    public static async Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ApplyAsync(connection, cancellationToken);
    }

    public static async Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SchemaMigrationLock.AcquireAsync(connection, transaction, SchemaJournal.Identity, cancellationToken);
        await ExecuteAsync(connection, transaction, IdentityMigrationV001.Journal, cancellationToken);

        var current = await CurrentVersionAsync(connection, transaction, cancellationToken);
        (int Version, string Name, string Sql)[] migrations =
        [
            (IdentityMigrationV001.Version, "instrument_aliases", IdentityMigrationV001.Up),
            (IdentityMigrationV002.Version, IdentityMigrationV002.Name, IdentityMigrationV002.Up),
            (IdentityMigrationV003.Version, IdentityMigrationV003.Name, IdentityMigrationV003.Up),
            (IdentityMigrationV004.Version, IdentityMigrationV004.Name, IdentityMigrationV004.Up),
            (IdentityMigrationV005.Version, IdentityMigrationV005.Name, IdentityMigrationV005.Up),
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
            INSERT INTO schema_migrations (version, name)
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
            "SELECT COALESCE(MAX(version), 0) FROM schema_migrations",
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
