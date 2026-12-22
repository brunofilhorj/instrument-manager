using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>
/// Migrações do Registry e do diário de eventos. Rodar de novo não faz nada.
/// </summary>
public static class AdminSchema
{
    public static SchemaRunner Runner { get; } = new("admin_schema_migrations",
    [
        new(AdminMigrationV001.Version, AdminMigrationV001.Name, AdminMigrationV001.Up),
        new(AdminMigrationV002.Version, AdminMigrationV002.Name, AdminMigrationV002.Up),
        new(AdminMigrationV003.Version, AdminMigrationV003.Name, AdminMigrationV003.Up),
    ]);

    public static Task ApplyAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(dataSource, cancellationToken);
}
