using InstrumentManager.Landing.Persistence;
using Npgsql;

namespace InstrumentManager.Landing;

/// <summary>
/// Aplica o schema do Landing antes do worker aceitar mensagens.
/// </summary>
public sealed class LandingDatabaseInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await LandingSchema.ApplyAsync(connection, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
