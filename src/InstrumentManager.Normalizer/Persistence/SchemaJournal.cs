using Npgsql;

namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Reads the applied version of a schema journal. Missing table means version 0.
/// </summary>
public static class SchemaJournal
{
    public const string Identity = "schema_migrations";
    public const string Normalizer = "normalizer_schema_migrations";

    public static Task<int> IdentityVersionAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default) =>
        ReadAsync(connection, Identity, cancellationToken);

    public static Task<int> NormalizerVersionAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default) =>
        ReadAsync(connection, Normalizer, cancellationToken);

    private static async Task<int> ReadAsync(
        NpgsqlConnection connection,
        string table,
        CancellationToken cancellationToken)
    {
        await using var exists = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", connection);
        exists.Parameters.AddWithValue("table", "public." + table);
        if (await exists.ExecuteScalarAsync(cancellationToken) is not true)
            return 0;

        await using var version = new NpgsqlCommand(
            $"SELECT COALESCE(MAX(version), 0) FROM {table}",
            connection);
        var scalar = await version.ExecuteScalarAsync(cancellationToken);
        return scalar is int current ? current : Convert.ToInt32(scalar);
    }
}
