using System.Text.Json;

namespace InstrumentManager.Contracts;

/// <summary>
/// One side of an identity conflict, as the curator compares it: a known instrument (value of the disputed claim) or
/// the line the source sent (<see cref="DqConflictDetected.Incoming"/>). It is a picture of the moment of the conflict.
/// </summary>
/// <param name="CurrentLineId">The security id that feeds the instrument today, among the ones it has had.</param>
public sealed record IdentityParty(
    string? Name,
    string? Kind,
    string? Market,
    string? Segment,
    string? CurrentLineId,
    IReadOnlyList<IdentityCode> Identifiers)
{
    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, JsonSerializerOptions.Web);
}

public sealed record IdentityCode(string Type, string Value);
