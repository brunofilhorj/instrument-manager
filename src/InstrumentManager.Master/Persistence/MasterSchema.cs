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
    ]);

    public static Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connectionString, cancellationToken);

    public static Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connection, cancellationToken);
}
