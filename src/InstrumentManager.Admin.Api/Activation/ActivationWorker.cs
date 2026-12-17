namespace InstrumentManager.Admin.Api.Activation;

/// <summary>
/// Roda o <see cref="DueVersionActivator"/> a cada <see cref="Interval"/>: uma versão com vigência futura fica Active
/// no máximo um intervalo depois do <c>effective_from</c>.
/// </summary>
public sealed class ActivationWorker(DueVersionActivator activator, ILogger<ActivationWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var activated = await activator.ActivateDueAsync(stoppingToken);
                if (activated.Count > 0)
                    logger.LogInformation("Activated {Count} registry versions that became effective.", activated.Count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Admin.Api failed to activate effective registry versions.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
