using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Migrações de identidade: <c>instrument</c>, <c>security</c>, aliases, quarentena e outbox.
/// </summary>
public static class IdentitySchema
{
    public const string GlobalActiveIndex = "ux_instrument_aliases_global_active";
    public const string SourceActiveIndex = "ux_instrument_aliases_source_active";

    public static SchemaRunner Runner { get; } = new("schema_migrations",
    [
        new(IdentityMigrationV001.Version, IdentityMigrationV001.Name, IdentityMigrationV001.Up),
    ]);

    public static Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connectionString, cancellationToken);

    public static Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default) =>
        Runner.ApplyAsync(connection, cancellationToken);
}
