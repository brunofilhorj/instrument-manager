using InstrumentManager.Landing.Persistence;
using InstrumentManager.Master;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class SchemaOwnershipTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Concurrent_identity_migrations_apply_once()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();

        await Task.WhenAll(
            IdentitySchema.ApplyAsync(connectionString),
            IdentitySchema.ApplyAsync(connectionString),
            IdentitySchema.ApplyAsync(connectionString));

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        Assert.Equal(IdentitySchema.Runner.CurrentVersion, await IdentitySchema.Runner.AppliedVersionAsync(connection));
        Assert.Equal(1, await CountAsync(connection, "SELECT count(*) FROM schema_migrations WHERE version = 1"));
    }

    [Fact]
    public async Task Master_initializer_waits_for_owner_schemas_and_does_not_create_them()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        using var master = BuildMaster(connectionString);
        var initializer = master.Services.GetServices<IHostedService>().OfType<MasterDatabaseInitializer>().Single();

        var start = initializer.StartAsync(CancellationToken.None);
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        Assert.False(start.IsCompleted);

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            Assert.Equal(0, await IdentitySchema.Runner.AppliedVersionAsync(connection));
            Assert.False(await TableExistsAsync(connection, "instrument"));
            Assert.False(await TableExistsAsync(connection, "master_schema_migrations"));
        }

        await LandingSchema.ApplyAsync(connectionString);
        await IdentitySchema.ApplyAsync(connectionString);
        await NormalizerSchema.ApplyAsync(connectionString);
        await start.WaitAsync(TimeSpan.FromSeconds(10));

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            Assert.Equal(IdentitySchema.Runner.CurrentVersion, await IdentitySchema.Runner.AppliedVersionAsync(connection));
            Assert.True(await TableExistsAsync(connection, "instrument_read"));
        }
    }

    [Fact]
    public async Task Master_initializer_fails_at_once_when_an_owner_schema_has_drifted()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        await LandingSchema.ApplyAsync(connectionString);
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "UPDATE landing_schema_migrations SET checksum = 'other' WHERE version = 1", connection);
            await command.ExecuteNonQueryAsync();
        }

        using var master = BuildMaster(connectionString);
        var initializer = master.Services.GetServices<IHostedService>().OfType<MasterDatabaseInitializer>().Single();

        var error = await Assert.ThrowsAsync<SchemaDriftException>(
            () => initializer.StartAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal(LandingSchema.Runner.Journal, error.Journal);
    }

    private static IHost BuildMaster(string connectionString)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Master"] = connectionString,
            ["Master:StoragePath"] = Path.GetTempPath(),
        });
        builder.Services.AddMaster(builder.Configuration);
        return builder.Build();
    }

    private static async Task<bool> TableExistsAsync(NpgsqlConnection connection, string table)
    {
        await using var command = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", connection);
        command.Parameters.AddWithValue("table", "public." + table);
        return await command.ExecuteScalarAsync() is true;
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync() ?? 0L);
    }
}
