namespace InstrumentManager.Quality.Sla;

/// <summary>
/// Roda o job de SLA e frescor a cada <see cref="Interval"/>. Uma falha fica no log e a próxima volta tenta de novo.
/// </summary>
public sealed class SlaWorker(SlaJob job, ILogger<SlaWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await job.RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Quality failed to evaluate SLA and source freshness.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
