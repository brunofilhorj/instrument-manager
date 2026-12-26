using System.Text.Json;

namespace InstrumentManager.Master.Provenance;

/// <summary>A value the survivorship chose, with both clocks: the market period and when the system knew.</summary>
public sealed record ResolvedValue(
    JsonElement Value,
    Guid WinningClaimId,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    DateTimeOffset RecordedAt);
