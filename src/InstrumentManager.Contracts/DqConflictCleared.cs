using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

/// <summary>
/// The conflict no longer exists and nobody has to decide it. It closes the open issue of the same
/// <paramref name="InstrumentId"/>, <paramref name="Path"/> and <paramref name="Category"/>.
/// </summary>
public sealed record DqConflictCleared(
    string InstrumentId,
    string Path,
    [property: JsonRequired] DqCategory Category,
    string Reason);
