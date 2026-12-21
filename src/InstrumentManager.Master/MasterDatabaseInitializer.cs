using InstrumentManager.Master.Persistence;
using Npgsql;

namespace InstrumentManager.Master;

/// <summary>
/// Waits until Landing and Normalizer have applied the schemas the Master reads, then applies the Master write schema.
/// </summary>
public sealed class MasterDatabaseInitializer(
    NpgsqlDataSource dataSource,
    ILogger<MasterDatabaseInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await OwnerSchema.WaitAsync(dataSource, logger, cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await MasterSchema.ApplyAsync(connection, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
