using InstrumentManager.Landing.Retention;

namespace InstrumentManager.Landing;

/// <summary>
/// Roda a retenção dos lotes uma vez por hora. Prazo zero na política guarda tudo.
/// </summary>
public sealed class LandingRetentionWorker(
    LandingRetentionCleaner cleaner,
    ILogger<LandingRetentionWorker> logger) : BackgroundService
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
                    logger.LogInformation("Purged {Count} expired raw batches.", purged);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Landing failed to purge expired raw batches.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
