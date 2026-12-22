using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Identity;

/// <summary>What the identifiers of a reference point to.</summary>
public abstract record ReferenceMatch
{
    private ReferenceMatch()
    {
    }

    public sealed record Found(Guid InstrumentId, InstrumentKind Kind) : ReferenceMatch;

    /// <summary>The identifiers disagree or are ambiguous; a curator will see it.</summary>
    public sealed record Quarantined : ReferenceMatch;

    public sealed record NotFound : ReferenceMatch;
}
