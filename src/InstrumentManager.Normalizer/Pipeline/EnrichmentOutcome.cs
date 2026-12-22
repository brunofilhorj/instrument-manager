namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>What happened to one enrichment item.</summary>
/// <param name="SkipReason">One of <c>IngestSkipReasons</c>. Missing when the item was published.</param>
/// <param name="Detail">Explains the reason, for the batch summary.</param>
public sealed record EnrichmentOutcome(string? SkipReason, string? Detail)
{
    public static EnrichmentOutcome Published { get; } = new(null, null);
}
