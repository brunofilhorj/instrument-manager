using InstrumentManager.Master.Pipeline;

namespace InstrumentManager.Master;

/// <summary>
/// Recalcula, de hora em hora, os campos cujo override de curadoria já passou da validade.
/// O claim vencido deixa de valer no engine; o job só devolve o campo ao cálculo.
/// </summary>
public sealed class CuratorshipExpiryWorker(
    CandidateApplier applier,
    ILogger<CuratorshipExpiryWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var changed = await applier.ExpireCuratorshipAsync(stoppingToken);
                if (changed > 0)
                    logger.LogInformation("Expired curatorship overrides on {Count} instruments.", changed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Master failed to expire curatorship overrides.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
