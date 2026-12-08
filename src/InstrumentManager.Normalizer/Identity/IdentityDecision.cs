namespace InstrumentManager.Normalizer.Identity;

public abstract record IdentityDecision
{
    private IdentityDecision()
    {
    }

    public sealed record Resolved(Guid InstrumentId, bool Created) : IdentityDecision;

    public sealed record Quarantined(Guid QuarantineId, string Reason, IReadOnlyList<Guid> InstrumentIds) : IdentityDecision;

    public sealed record Unresolved(Guid PendingId) : IdentityDecision;
}
