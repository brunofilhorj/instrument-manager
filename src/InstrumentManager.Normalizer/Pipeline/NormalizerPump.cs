using InstrumentManager.Telemetry;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Drena a inbox. O ack do lote, com o resumo, só entra depois do mapeamento e da publicação dos candidates.
/// Cada lote abre um span filho do span do Landing, que cobre a publicação dos candidates e o resumo na outbox.
/// </summary>
public sealed class NormalizerPump(NormalizerInbox inbox, CandidateProcessor processor)
{
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        var pending = await inbox.PendingAsync(cancellationToken);
        foreach (var batch in pending)
        {
            using var activity = PipelineTracing.StartStage("normalizer normalize", batch.BatchId, batch.TraceParent);
            activity?.SetTag(PipelineTracing.SourceIdTag, batch.SourceId);
            var normalized = await processor.HandleAsync(batch, cancellationToken);
            await inbox.AcknowledgeAsync(batch, normalized.Summary, cancellationToken);
        }

        return pending.Count;
    }
}
