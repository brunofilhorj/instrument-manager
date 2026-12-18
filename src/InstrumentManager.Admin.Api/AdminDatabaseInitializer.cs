using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Admin.Api.Registry;
using Npgsql;

namespace InstrumentManager.Admin.Api;

/// <summary>
/// Aplica o schema do Registry e faz a carga inicial antes de a API atender. As duas etapas são
/// idempotentes: um item que já existe não é recarregado, mesmo que o padrão do código tenha mudado.
/// </summary>
public sealed class AdminDatabaseInitializer(
    NpgsqlDataSource dataSource,
    RegistryStore registry,
    IHostEnvironment environment) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await AdminSchema.ApplyAsync(dataSource, cancellationToken);
        await registry.SeedAsync(RegistrySeed.FromDefaults(environment.EnvironmentName), cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
