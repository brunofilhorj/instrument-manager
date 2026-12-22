using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Migrações de identidade: <c>instrument</c>, <c>security</c>, aliases e quarentena.
/// </summary>
public static class IdentitySchema
{
    public const string GlobalActiveIndex = "ux_instrument_aliases_global_active";
    public const string SourceActiveIndex = "ux_instrument_aliases_source_active";

    public static SchemaRunner Runner { get; } = new("schema_migrations",
    [
        new(IdentityMigrationV001.Version, IdentityMigrationV001.Name, IdentityMigrationV001.Up),
        new(IdentityMigrationV002.Version, IdentityMigrationV002.Name, IdentityMigrationV002.Up),
        new(IdentityMigrationV003.Version, IdentityMigrationV003.Name, IdentityMigrationV003.Up),
        new(IdentityMigrationV004.Version, IdentityMigrationV004.Name, IdentityMigrationV004.Up),
        new(IdentityMigrationV005.Version, IdentityMigrationV005.Name, IdentityMigrationV005.Up),
    ]);

    public static Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connectionString, cancellationToken);

    public static Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connection, cancellationToken);
}
