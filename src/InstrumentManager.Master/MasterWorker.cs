using InstrumentManager.Master.Pipeline;

namespace InstrumentManager.Master;

/// <summary>
/// Consome <c>instrument.candidate</c> e aplica claims, survivorship e outbox.
/// </summary>
public sealed class MasterWorker(CandidateInbox inbox, CandidateApplier applier, ILogger<MasterWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var candidate in inbox.ReadAllAsync(stoppingToken))
        {
            try
            {
                var result = await applier.ApplyAsync(candidate, stoppingToken);
                if (result.Published)
                    logger.LogInformation(
                        "Applied candidate {EventId} as {EventType}.",
                        candidate.EventId,
                        result.EventType);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Master failed to apply candidate {EventId}.", candidate.EventId);
            }
        }
    }
}
