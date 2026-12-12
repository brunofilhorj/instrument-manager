using InstrumentManager.Master.Pipeline;

namespace InstrumentManager.Master;

/// <summary>
/// Drena a outbox. Com Kafka desligado, a publicação é o log estruturado.
/// </summary>
public sealed class OutboxWorker(OutboxDispatcher dispatcher, ILogger<OutboxWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var drained = await dispatcher.DrainAsync(stoppingToken);
                if (drained > 0)
                    logger.LogInformation("Published {Count} outbox events.", drained);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Master failed to drain the outbox.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
