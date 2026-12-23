namespace InstrumentManager.Normalizer.Identity;

public abstract record IdentityDecision
{
    private IdentityDecision()
    {
    }

    public sealed record Resolved(Guid InstrumentId, bool Created) : IdentityDecision;

    public sealed record Quarantined(Guid QuarantineId, string Reason, IReadOnlyList<Guid> InstrumentIds) : IdentityDecision;

    /// <summary>No instrument, and the source may not create one.</summary>
    public sealed record Unresolved : IdentityDecision;
}
