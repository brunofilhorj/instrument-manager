using Npgsql;
using Testcontainers.PostgreSql;

namespace InstrumentManager.Integration.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();

    /// <summary>
    /// Cria um banco vazio no mesmo container, para testes que contam linhas do banco inteiro
    /// e não podem enxergar o que outras classes da coleção gravaram.
    /// </summary>
    public async Task<string> CreateIsolatedDatabaseAsync()
    {
        var name = "isolated_" + Guid.CreateVersion7().ToString("n");
        await using (var connection = new NpgsqlConnection(ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await command.ExecuteNonQueryAsync();
        }

        // Cada banco tem o próprio pool. Com o padrão de 300 s, as conexões ociosas dos testes já encerrados
        // se acumulam até o limite do servidor (53300).
        return new NpgsqlConnectionStringBuilder(ConnectionString)
        {
            Database = name,
            ConnectionIdleLifetime = 2,
            ConnectionPruningInterval = 1,
        }.ConnectionString;
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
