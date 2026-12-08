using Npgsql;

namespace InstrumentManager.Normalizer.Persistence;

public static class IdentitySchema
{
    public const string GlobalActiveIndex = "ux_instrument_aliases_global_active";
    public const string SourceActiveIndex = "ux_instrument_aliases_source_active";

    public static async Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ApplyAsync(connection, cancellationToken);
    }

    public static async Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(connection, transaction, IdentityMigrationV001.Journal, cancellationToken);

        var current = await CurrentVersionAsync(connection, transaction, cancellationToken);
        if (current < IdentityMigrationV001.Version)
        {
            await ExecuteAsync(connection, transaction, IdentityMigrationV001.Up, cancellationToken);
            await ExecuteAsync(
                connection,
                transaction,
                """
                INSERT INTO schema_migrations (version, name)
                VALUES (1, 'instrument_aliases')
                """,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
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
