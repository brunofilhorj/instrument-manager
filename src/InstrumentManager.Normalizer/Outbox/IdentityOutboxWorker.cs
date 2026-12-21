namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Drena a <c>normalizer_outbox</c> a cada <see cref="Interval"/>. Uma falha fica no log e a próxima volta tenta de novo.
/// </summary>
public sealed class IdentityOutboxWorker(IdentityOutboxDispatcher dispatcher, ILogger<IdentityOutboxWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var published = await dispatcher.DrainAsync(stoppingToken);
                if (published > 0)
                    logger.LogInformation("Published {Count} normalizer outbox events.", published);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Normalizer failed to drain the outbox.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
