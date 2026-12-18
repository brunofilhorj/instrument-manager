using System.Text.Json;

namespace InstrumentManager.Contracts;

public sealed record DqResolved(
    string InstrumentId,
    string Path,
    string Decision,
    string WinningClaimId,
    string DecidedBy,
    DqCategory? Category = null,
    string? IssueId = null,
    JsonElement? Value = null,
    DateOnly? ValidTo = null,
    string? TargetInstrumentId = null);
