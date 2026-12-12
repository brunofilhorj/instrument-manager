using InstrumentManager.Master.Persistence;
using Npgsql;

namespace InstrumentManager.Master;

/// <summary>
/// Aplica o schema de escrita antes do worker consumir candidatos.
/// </summary>
public sealed class MasterDatabaseInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await MasterSchema.ApplyAsync(connection, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
