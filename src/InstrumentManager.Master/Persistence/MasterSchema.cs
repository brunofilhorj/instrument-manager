using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Aplica o schema de escrita do Master. Exige <c>instrument</c> e <c>security</c> da migração de identidade.
/// </summary>
public static class MasterSchema
{
    public static SchemaRunner Runner { get; } = new("master_schema_migrations",
    [
        new(MasterMigrationV001.Version, MasterMigrationV001.Name, MasterMigrationV001.Up),
        new(MasterMigrationV002.Version, MasterMigrationV002.Name, MasterMigrationV002.Up),
        new(MasterMigrationV003.Version, MasterMigrationV003.Name, MasterMigrationV003.Up),
        new(MasterMigrationV004.Version, MasterMigrationV004.Name, MasterMigrationV004.Up),
        new(MasterMigrationV005.Version, MasterMigrationV005.Name, MasterMigrationV005.Up),
        new(MasterMigrationV006.Version, MasterMigrationV006.Name, MasterMigrationV006.Up),
        new(MasterMigrationV007.Version, MasterMigrationV007.Name, MasterMigrationV007.Up),
        new(MasterMigrationV008.Version, MasterMigrationV008.Name, MasterMigrationV008.Up),
        new(MasterMigrationV009.Version, MasterMigrationV009.Name, MasterMigrationV009.Up),
    ]);

    public static Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connectionString, cancellationToken);

    public static Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connection, cancellationToken);
}
