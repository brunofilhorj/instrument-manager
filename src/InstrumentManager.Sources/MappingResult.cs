namespace InstrumentManager.Sources;

/// <summary>Why an item of the payload did not become a claim set.</summary>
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
/// What a mapper made of one item: a claim set, or a discard with its reason. Never both.
/// </summary>
public sealed record MappingResult
{
    private MappingResult(InstrumentClaimSet? claimSet, MappingDiscard? discard, string? reason)
    {
        ClaimSet = claimSet;
        Discard = discard;
        Reason = reason;
    }

    public InstrumentClaimSet? ClaimSet { get; }

    public MappingDiscard? Discard { get; }

    public string? Reason { get; }

    public static MappingResult Mapped(InstrumentClaimSet claimSet)
    {
        ArgumentNullException.ThrowIfNull(claimSet);
        return new MappingResult(claimSet, null, null);
    }

    public static MappingResult Discarded(MappingDiscard discard, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new MappingResult(null, discard, reason);
    }
}

public static class MappingResultExtensions
{
    /// <summary>Only the mapped items.</summary>
    public static IEnumerable<InstrumentClaimSet> ClaimSets(this IEnumerable<MappingResult> results) =>
        results.Select(result => result.ClaimSet).OfType<InstrumentClaimSet>();
}
