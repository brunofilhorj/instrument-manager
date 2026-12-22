using Npgsql;

namespace InstrumentManager.Persistence;

/// <summary>
/// Aplica as migrações de um diário, em ordem e numa transação. O diário guarda o checksum de cada uma, e um banco
/// criado por outro SQL falha com <see cref="SchemaDriftException"/> em vez de seguir com a tabela antiga.
/// </summary>
/// <param name="journal">Nome da tabela do diário. É constante do código, nunca entrada externa.</param>
/// <param name="migrations">Migrações em ordem crescente de versão.</param>
public sealed class SchemaRunner(string journal, IReadOnlyList<SchemaMigration> migrations)
{
    public string Journal { get; } = journal;

    public int CurrentVersion { get; } = migrations[^1].Version;

    public async Task ApplyAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ApplyAsync(connection, cancellationToken);
    }

    public async Task ApplyAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await ApplyAsync(connection, cancellationToken);
    }

    public async Task ApplyAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await LockAsync(connection, cancellationToken);
        var applied = await AppliedVersionAsync(connection, cancellationToken);
        await CreateJournalAsync(connection, cancellationToken);

        foreach (var migration in migrations.Where(migration => migration.Version > applied))
        {
            await ExecuteAsync(connection, migration.Sql, cancellationToken);
            await RecordAsync(connection, migration, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Última versão aplicada; zero quando o diário ainda não existe.</summary>
    /// <exception cref="SchemaDriftException">O que foi aplicado não é o que está no código.</exception>
    public async Task<int> AppliedVersionAsync(NpgsqlConnection connection, CancellationToken cancellationToken = default)
    {
        if (!await JournalExistsAsync(connection, cancellationToken))
            return 0;

        if (!await HasChecksumAsync(connection, cancellationToken))
            throw new SchemaDriftException(Journal, "criado antes do checksum");

        var applied = 0;
        await using var command = new NpgsqlCommand($"SELECT version, checksum FROM {Journal} ORDER BY version", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            applied = reader.GetInt32(0);
            EnsureKnown(applied, reader.GetString(1));
        }

        return applied;
    }

    private void EnsureKnown(int version, string checksum)
    {
        var migration = migrations.SingleOrDefault(candidate => candidate.Version == version)
            ?? throw new SchemaDriftException(Journal, $"a versão {version} não existe no código");
        if (migration.Checksum != checksum)
            throw new SchemaDriftException(Journal, $"a versão {version} mudou depois de aplicada");
    }

    // Duas réplicas do mesmo host não criam as mesmas tabelas juntas.
    private async Task LockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@journal, 0))",
            connection);
        command.Parameters.AddWithValue("journal", Journal);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<bool> JournalExistsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT to_regclass(@journal) IS NOT NULL", connection);
        command.Parameters.AddWithValue("journal", Journal);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private async Task<bool> HasChecksumAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM pg_attribute
                WHERE attrelid = to_regclass(@journal) AND attname = 'checksum' AND NOT attisdropped)
            """,
            connection);
        command.Parameters.AddWithValue("journal", Journal);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private Task CreateJournalAsync(NpgsqlConnection connection, CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            $"""
            CREATE TABLE IF NOT EXISTS {Journal} (
                version integer PRIMARY KEY,
                name text NOT NULL,
                checksum text NOT NULL,
                applied_at timestamptz NOT NULL DEFAULT now()
            );
            """,
            cancellationToken);

    private async Task RecordAsync(
        NpgsqlConnection connection,
        SchemaMigration migration,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"INSERT INTO {Journal} (version, name, checksum) VALUES (@version, @name, @checksum)",
            connection);
        command.Parameters.AddWithValue("version", migration.Version);
        command.Parameters.AddWithValue("name", migration.Name);
        command.Parameters.AddWithValue("checksum", migration.Checksum);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
