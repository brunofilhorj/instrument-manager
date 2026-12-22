using System.Diagnostics;
using InstrumentManager.Telemetry;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Drena a inbox. O ack do lote, com o resumo, só entra depois do mapeamento e da publicação dos candidates.
/// Cada lote abre um span filho do span do Landing, que cobre a publicação dos candidates e o resumo na outbox.
/// A falha de um lote fica registrada em <see cref="BatchAttempts"/> e a drenagem segue para o próximo.
/// </summary>
public sealed class NormalizerPump(
    NormalizerInbox inbox,
    CandidateProcessor processor,
    BatchAttempts attempts,
    BatchBacklogMetrics metrics,
    ILogger<NormalizerPump> logger)
{
    /// <summary>Returns how many batches were normalized, not counting the ones that failed.</summary>
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        var normalized = 0;
        foreach (var batch in await inbox.PendingAsync(cancellationToken))
        {
            if (await TryNormalizeAsync(batch, cancellationToken))
                normalized++;
        }

        metrics.Record(await attempts.BacklogAsync(cancellationToken));
        return normalized;
    }

    private async Task<bool> TryNormalizeAsync(StoredBatch batch, CancellationToken cancellationToken)
    {
        using var activity = PipelineTracing.StartStage("normalizer normalize", batch.BatchId, batch.TraceParent);
        activity?.SetTag(PipelineTracing.SourceIdTag, batch.SourceId);
        try
        {
            var result = await processor.HandleAsync(batch, cancellationToken);
            await inbox.AcknowledgeAsync(batch, result.Summary, cancellationToken);
            return true;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);

            // With the database down this throws too, and no attempt is spent on an outage of our own.
            var failure = await attempts.RecordFailureAsync(batch.BatchId, exception, cancellationToken);
            LogFailure(batch, failure, exception);
            return false;
        }
    }

    private void LogFailure(StoredBatch batch, BatchFailure failure, Exception exception)
    {
        if (failure.Quarantined)
        {
            logger.LogError(
                exception,
                "Batch {BatchId} from {SourceId} quarantined after {Attempts} attempts. Fix the cause and run retry --batch.",
                batch.BatchId,
                batch.SourceId,
                failure.Attempts);
            return;
        }

        logger.LogWarning(
            exception,
            "Batch {BatchId} from {SourceId} failed on attempt {Attempts}. Next attempt at {NextAttemptAt}.",
            batch.BatchId,
            batch.SourceId,
            failure.Attempts,
            failure.NextAttemptAt);
    }
}
