using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Diário próprio do Normalizer, separado do de identidade e do Landing. Inclui a inbox de candidates.
/// </summary>
public static class NormalizerSchema
{
    public static SchemaRunner Runner { get; } = new("normalizer_schema_migrations",
    [
        new(NormalizerMigrationV001.Version, NormalizerMigrationV001.Name, NormalizerMigrationV001.Up),
        new(NormalizerMigrationV002.Version, NormalizerMigrationV002.Name, NormalizerMigrationV002.Up),
    ]);

    public static Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connectionString, cancellationToken);

    public static Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connection, cancellationToken);
}
