using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Carrega a configuração antes do host seguir a subida e, enquanto algum item estiver no fallback,
/// tenta o Registry de novo a cada <see cref="RegistryClientOptions.RetryInterval"/>. Sem isso, o host que
/// subiu com o Admin.Api fora do ar só voltaria ao Registry na próxima mudança publicada.
/// </summary>
public sealed class RegistryClientWorker(
    RegistryConfigCatalog catalog,
    RegistryClientOptions options,
    TimeProvider time) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await catalog.LoadAllAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.RetryInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (catalog.HasFallbacks)
                await catalog.RetryFallbacksAsync(stoppingToken);
        }
    }
}
