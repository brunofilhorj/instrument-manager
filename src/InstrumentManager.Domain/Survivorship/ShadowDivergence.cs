using System.Text.Json;
using InstrumentManager.Contracts;

namespace InstrumentManager.Domain;

/// <summary>
/// A difference between the Active-only resolution and the resolution including Shadow claims.
/// </summary>
public sealed record ShadowDivergence(
    string SourceId,
    JsonElement ActiveValue,
    JsonElement ShadowValue,
    ResolutionOutcome Outcome);
