using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Migrações do Landing. O diário é próprio para não se misturar com o de identidade.
/// </summary>
public static class LandingSchema
{
    public static SchemaRunner Runner { get; } = new("landing_schema_migrations",
    [
        new(LandingMigrationV001.Version, LandingMigrationV001.Name, LandingMigrationV001.Up),
        new(LandingMigrationV002.Version, LandingMigrationV002.Name, LandingMigrationV002.Up),
        new(LandingMigrationV003.Version, LandingMigrationV003.Name, LandingMigrationV003.Up),
    ]);

    public static Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connectionString, cancellationToken);

    public static Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connection, cancellationToken);
}
