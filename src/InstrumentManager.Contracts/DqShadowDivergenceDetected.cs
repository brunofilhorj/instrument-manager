using System.Text.Json;

namespace InstrumentManager.Contracts;

public sealed record DqShadowDivergenceDetected(
    string InstrumentId,
    string Path,
    string SourceId,
    JsonElement ActiveValue,
    JsonElement ShadowValue,
    string Outcome);
