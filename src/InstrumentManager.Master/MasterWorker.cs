using InstrumentManager.Master.Pipeline;

namespace InstrumentManager.Master;

/// <summary>
/// Drena a <c>candidate_inbox</c>: aplica claims, survivorship e outbox de cada <c>instrument.candidate</c>.
/// </summary>
public sealed class MasterWorker(CandidateInbox inbox, ILogger<MasterWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var drain = await inbox.DrainAsync(stoppingToken);
                if (drain.Processed > 0 || drain.Failed > 0)
                    logger.LogInformation(
                        "Candidate inbox drained: {Processed} processed, {Failed} failed.",
                        drain.Processed,
                        drain.Failed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Master failed to drain the candidate inbox.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
