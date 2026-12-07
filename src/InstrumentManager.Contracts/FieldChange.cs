using System.Text.Json;

namespace InstrumentManager.Contracts;

public sealed record FieldChange(
    string Path,
    JsonElement? Old,
    JsonElement? New,
    ResolutionOutcome Outcome,
    string WinningSourceId);
