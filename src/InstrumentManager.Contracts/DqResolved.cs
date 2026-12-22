using System.Text.Json;
using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

public sealed record DqResolved(
    string InstrumentId,
    string Path,
    string Decision,
    string WinningClaimId,
    string DecidedBy,
    [property: JsonRequired] DqCategory Category,
    string? IssueId = null,
    JsonElement? Value = null,
    DateOnly? ValidTo = null,
    string? TargetInstrumentId = null);
