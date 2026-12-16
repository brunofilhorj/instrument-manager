using InstrumentManager.Master.Pipeline;

namespace InstrumentManager.Master;

/// <summary>
/// Roda a limpeza da <c>candidate_inbox</c> uma vez por hora. Com a retenção desligada, não faz nada.
/// </summary>
public sealed class CandidateInboxRetentionWorker(
    CandidateInboxCleaner cleaner,
    ILogger<CandidateInboxRetentionWorker> logger) : BackgroundService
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
                    logger.LogInformation("Purged {Count} processed candidates from the inbox.", purged);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Master failed to purge the candidate inbox.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
