using InstrumentManager.Master.Pipeline;

namespace InstrumentManager.Master;

/// <summary>
/// Roda a limpeza da outbox publicada uma vez por hora. Com a retenção desligada, não faz nada.
/// </summary>
public sealed class OutboxRetentionWorker(
    OutboxCleaner cleaner,
    ILogger<OutboxRetentionWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var purged = await cleaner.PurgeAsync(stoppingToken);
                if (purged > 0)
                    logger.LogInformation("Purged {Count} published outbox events.", purged);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Master failed to purge the published outbox.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
