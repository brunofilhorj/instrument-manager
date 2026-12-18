using InstrumentManager.Quality.Persistence;
using Npgsql;

namespace InstrumentManager.Quality;

/// <summary>Aplica o schema do Quality antes de a API atender. Rodar de novo não muda o que já foi aplicado.</summary>
public sealed class QualityDatabaseInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        QualitySchema.ApplyAsync(dataSource, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
