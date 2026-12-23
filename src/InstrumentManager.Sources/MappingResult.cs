using InstrumentManager.Contracts;

namespace InstrumentManager.Sources;

/// <summary>Why an item of the payload was not mapped.</summary>
public enum MappingDiscard
{
    /// <summary>The mapper could not interpret the item.</summary>
    Unmapped,

    /// <summary>The mapper does not cover the item's class, by design.</summary>
    OutOfScope,

    /// <summary>The item needs a person to look at it.</summary>
    Quarantined,
}

/// <summary>
/// What a mapper made of one item: a claim set, an enrichment item, or a discard with its reason. Always exactly one.
/// </summary>
public sealed record MappingResult
{
    private MappingResult(InstrumentClaimSet? claimSet, EnrichmentSubmission? enrichment, MappingDiscard? discard, string? reason)
    {
        ClaimSet = claimSet;
        Enrichment = enrichment;
        Discard = discard;
        Reason = reason;
    }

    public InstrumentClaimSet? ClaimSet { get; }

    public EnrichmentSubmission? Enrichment { get; }

    public MappingDiscard? Discard { get; }

    public string? Reason { get; }

    public static MappingResult Mapped(InstrumentClaimSet claimSet)
    {
        ArgumentNullException.ThrowIfNull(claimSet);
        return new MappingResult(claimSet, null, null, null);
    }

    public static MappingResult Enriched(EnrichmentSubmission enrichment)
    {
        ArgumentNullException.ThrowIfNull(enrichment);
        return new MappingResult(null, enrichment, null, null);
    }

    public static MappingResult Discarded(MappingDiscard discard, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new MappingResult(null, null, discard, reason);
    }
}

public static class MappingResultExtensions
{
    /// <summary>Only the items mapped to claims.</summary>
    public static IEnumerable<InstrumentClaimSet> ClaimSets(this IEnumerable<MappingResult> results) =>
        results.Select(result => result.ClaimSet).OfType<InstrumentClaimSet>();
}
