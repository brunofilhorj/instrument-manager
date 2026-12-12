using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Normalizer;

/// <summary>
/// Cria as tabelas de identidade e a inbox do Normalizer antes do worker ler lotes.
/// </summary>
public sealed class NormalizerDatabaseInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await IdentitySchema.ApplyAsync(connection, cancellationToken);
        await NormalizerSchema.ApplyAsync(connection, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
