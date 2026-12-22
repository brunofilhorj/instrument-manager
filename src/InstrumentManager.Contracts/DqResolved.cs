using System.Text.Json;
using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

/// <param name="EnrichmentItemId">The item the curator saw, so that a decision about a replaced item is refused.</param>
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
    string? TargetInstrumentId = null,
    string? EnrichmentItemId = null);
