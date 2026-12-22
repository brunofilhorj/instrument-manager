using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Quality.Persistence;

/// <summary>
/// Migrações do Quality. Rodar de novo não faz nada.
/// </summary>
public static class QualitySchema
{
    public static SchemaRunner Runner { get; } = new("quality_schema_migrations",
    [
        new(QualityMigrationV001.Version, QualityMigrationV001.Name, QualityMigrationV001.Up),
    ]);

    public static Task ApplyAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(dataSource, cancellationToken);
}
