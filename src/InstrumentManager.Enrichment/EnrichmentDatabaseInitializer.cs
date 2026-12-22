using InstrumentManager.Enrichment.Persistence;
using Npgsql;

namespace InstrumentManager.Enrichment;

/// <summary>Applies the schema of the host before it consumes anything. Running it again changes nothing.</summary>
public sealed class EnrichmentDatabaseInitializer(NpgsqlDataSource dataSource) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        EnrichmentSchema.ApplyAsync(dataSource, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
