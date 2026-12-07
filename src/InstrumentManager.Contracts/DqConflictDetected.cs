using System.Text.Json;

namespace InstrumentManager.Contracts;

public sealed record DqConflictDetected(
    string InstrumentId,
    string Path,
    IReadOnlyList<DisputedClaim> Claims,
    string Reason);

public sealed record DisputedClaim(
    string ClaimId,
    string SourceId,
    JsonElement Value);
