namespace InstrumentManager.Enrichment.Outbox;

/// <summary>Drains the outbox every <see cref="Interval"/>. A failure goes to the log and the next round tries again.</summary>
public sealed class OutboxWorker(OutboxDispatcher dispatcher, ILogger<OutboxWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await dispatcher.DrainAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Enrichment failed to drain the outbox.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
