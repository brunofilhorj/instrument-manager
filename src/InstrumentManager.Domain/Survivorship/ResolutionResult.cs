using InstrumentManager.Contracts;

namespace InstrumentManager.Domain;

public sealed record ResolutionResult(
    ResolutionOutcome Outcome,
    ResolvedField? Next,
    IReadOnlyList<Guid> WinningClaimIds,
    IReadOnlyList<Guid> LosingClaimIds,
    ConflictInfo? Conflict,
    IReadOnlyList<Guid> StaleClaimIds);
