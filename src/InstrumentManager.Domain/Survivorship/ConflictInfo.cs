namespace InstrumentManager.Domain;

public sealed record ConflictInfo(string Reason, IReadOnlyList<Guid> DisputedClaimIds);
