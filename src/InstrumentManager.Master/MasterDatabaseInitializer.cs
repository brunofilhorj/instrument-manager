using InstrumentManager.Master.Persistence;
using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Master;

/// <summary>
/// Aplica os schemas que o Master lê antes do worker consumir candidatos: identidade (instrumento e aliases),
/// Normalizer (<c>candidate_inbox</c>) e o modelo de escrita. As migrações são idempotentes, então a ordem
/// de subida dos hosts não importa.
/// </summary>
public sealed class MasterDatabaseInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await IdentitySchema.ApplyAsync(connection, cancellationToken);
        await NormalizerSchema.ApplyAsync(connection, cancellationToken);
        await MasterSchema.ApplyAsync(connection, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
