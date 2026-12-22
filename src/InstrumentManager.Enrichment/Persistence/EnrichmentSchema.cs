using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Enrichment.Persistence;

/// <summary>Migrations of the Enrichment host. Running them again does nothing.</summary>
public static class EnrichmentSchema
{
    public static SchemaRunner Runner { get; } = new("enrichment_schema_migrations",
    [
        new(EnrichmentMigrationV001.Version, EnrichmentMigrationV001.Name, EnrichmentMigrationV001.Up),
    ]);

    public static Task ApplyAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(dataSource, cancellationToken);
}
