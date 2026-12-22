using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class SchemaRunnerTests(PostgresFixture postgres)
{
    private const string Journal = "sample_schema_migrations";
    private static readonly SchemaMigration First = new(1, "sample", "CREATE TABLE sample (id integer PRIMARY KEY);");
    private static readonly SchemaMigration Second = new(2, "sample_name", "ALTER TABLE sample ADD COLUMN name text NULL;");

    [Fact]
    public async Task Empty_database_gets_every_migration_and_a_second_run_changes_nothing()
    {
        await using var connection = await OpenAsync();
        var runner = new SchemaRunner(Journal, [First, Second]);

        Assert.Equal(0, await runner.AppliedVersionAsync(connection));
        await runner.ApplyAsync(connection);
        var journal = await JournalAsync(connection);
        await runner.ApplyAsync(connection);

        Assert.Equal(2, await runner.AppliedVersionAsync(connection));
        Assert.Equal(journal, await JournalAsync(connection));
    }

    [Fact]
    public async Task Missing_migration_is_applied_over_a_matching_journal()
    {
        await using var connection = await OpenAsync();
        await new SchemaRunner(Journal, [First]).ApplyAsync(connection);

        var runner = new SchemaRunner(Journal, [First, Second]);
        await runner.ApplyAsync(connection);

        Assert.Equal(2, await runner.AppliedVersionAsync(connection));
    }

    [Fact]
    public async Task Migration_edited_after_it_was_applied_is_refused_and_changes_nothing()
    {
        await using var connection = await OpenAsync();
        await new SchemaRunner(Journal, [First]).ApplyAsync(connection);
        var journal = await JournalAsync(connection);
        var edited = new SchemaMigration(First.Version, First.Name, "CREATE TABLE sample (id bigint PRIMARY KEY);");

        var error = await Assert.ThrowsAsync<SchemaDriftException>(
            () => new SchemaRunner(Journal, [edited, Second]).ApplyAsync(connection));

        Assert.Equal(Journal, error.Journal);
        Assert.Contains("docker compose down -v", error.Message, StringComparison.Ordinal);
        Assert.Equal(journal, await JournalAsync(connection));
    }

    [Fact]
    public async Task Version_unknown_to_the_code_is_refused()
    {
        await using var connection = await OpenAsync();
        await new SchemaRunner(Journal, [First, Second]).ApplyAsync(connection);

        await Assert.ThrowsAsync<SchemaDriftException>(() => new SchemaRunner(Journal, [First]).ApplyAsync(connection));
    }

    [Fact]
    public async Task Phase_one_journal_without_checksum_is_refused()
    {
        await using var connection = await OpenAsync();
        await ExecuteAsync(connection, $"""
            CREATE TABLE {Journal} (
                version integer PRIMARY KEY, name text NOT NULL, applied_at timestamptz NOT NULL DEFAULT now());
            INSERT INTO {Journal} (version, name) VALUES (1, 'sample');
            """);

        await Assert.ThrowsAsync<SchemaDriftException>(() => new SchemaRunner(Journal, [First]).ApplyAsync(connection));
    }

    [Fact]
    public void Checksum_ignores_the_line_ending_of_the_checkout() =>
        Assert.Equal(
            new SchemaMigration(1, "sample", "SELECT 1;\nSELECT 2;").Checksum,
            new SchemaMigration(1, "sample", "SELECT 1;\r\nSELECT 2;").Checksum);

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(await postgres.CreateIsolatedDatabaseAsync());
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<string> JournalAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT string_agg(version || ':' || name || ':' || checksum || ':' || applied_at, ',' ORDER BY version) FROM {Journal}",
            connection);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
