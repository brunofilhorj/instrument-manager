using Npgsql;

namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Diário próprio do Normalizer, separado do de identidade e do Landing. Inclui a inbox de candidates.
/// </summary>
public static class NormalizerSchema
{
    public const int CurrentVersion = NormalizerMigrationV002.Version;

    public static async Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ApplyAsync(connection, cancellationToken);
    }

    public static async Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await SchemaMigrationLock.AcquireAsync(connection, transaction, SchemaJournal.Normalizer, cancellationToken);
        await ExecuteAsync(connection, transaction, NormalizerMigrationV001.Journal, cancellationToken);

        var current = await CurrentVersionAsync(connection, transaction, cancellationToken);
        (int Version, string Name, string Sql)[] migrations =
        [
            (NormalizerMigrationV001.Version, NormalizerMigrationV001.Name, NormalizerMigrationV001.Up),
            (NormalizerMigrationV002.Version, NormalizerMigrationV002.Name, NormalizerMigrationV002.Up),
        ];

        foreach (var migration in migrations.Where(migration => migration.Version > current))
        {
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
            INSERT INTO normalizer_schema_migrations (version, name)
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
            "SELECT COALESCE(MAX(version), 0) FROM normalizer_schema_migrations",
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
