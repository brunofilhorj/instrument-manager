using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>What happened to one enrichment item.</summary>
/// <param name="SkipReason">One of <c>IngestSkipReasons</c>. Missing when the item was published.</param>
/// <param name="Detail">Explains the reason, for the batch summary.</param>
/// <param name="Missing">Identifiers without an instrument yet. An item may go on without the optional ones.</param>
public sealed record EnrichmentOutcome(string? SkipReason, string? Detail, IReadOnlyList<NormalizedIdentifier> Missing)
{
    public bool Published => SkipReason is null;

    public bool Waits => Missing.Count > 0;
}
