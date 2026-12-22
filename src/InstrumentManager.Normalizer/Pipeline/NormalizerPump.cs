namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Drena a inbox. O ack do lote, com o resumo, só entra depois do mapeamento e da publicação dos candidates.
/// </summary>
public sealed class NormalizerPump(NormalizerInbox inbox, CandidateProcessor processor)
{
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        var pending = await inbox.PendingAsync(cancellationToken);
        foreach (var batch in pending)
        {
            var normalized = await processor.HandleAsync(batch, cancellationToken);
            await inbox.AcknowledgeAsync(batch, normalized.Summary, cancellationToken);
        }

        return pending.Count;
    }
}
