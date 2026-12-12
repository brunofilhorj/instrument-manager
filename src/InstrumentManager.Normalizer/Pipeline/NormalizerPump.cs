namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Drena a inbox. O ack do lote só entra depois do mapeamento e da publicação dos candidates.
/// </summary>
public sealed class NormalizerPump(NormalizerInbox inbox, CandidateProcessor processor)
{
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        var pending = await inbox.PendingAsync(cancellationToken);
        foreach (var batch in pending)
        {
            await processor.HandleAsync(batch, cancellationToken);
            await inbox.AcknowledgeAsync(batch.BatchId, cancellationToken);
        }

        return pending.Count;
    }
}
