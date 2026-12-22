using System.Text.Json;

namespace InstrumentManager.Contracts;

/// <summary>
/// Conflict that asks for curation. A missing category means <see cref="DqCategory.Field"/>,
/// so a payload written before the field existed stays a field conflict.
/// </summary>
public sealed record DqConflictDetected
{
    /// <summary>Path of an identity conflict. It is not a field path.</summary>
    public const string IdentityPath = "identity";

    public DqConflictDetected(
        string instrumentId,
        string path,
        IReadOnlyList<DisputedClaim> claims,
        string reason,
        DqCategory? category = null,
        Criticality? criticality = null,
        string? instrumentKind = null,
        string? instrumentName = null)
    {
        InstrumentId = instrumentId;
        Path = path;
        Claims = claims;
        Reason = reason;
        Category = category ?? DqCategory.Field;
        Criticality = criticality;
        InstrumentKind = instrumentKind;
        InstrumentName = instrumentName;
    }

    public string InstrumentId { get; init; }

    public string Path { get; init; }

    public IReadOnlyList<DisputedClaim> Claims { get; init; }

    public string Reason { get; init; }

    public DqCategory? Category { get; init; }

    public Criticality? Criticality { get; init; }

    public string? InstrumentKind { get; init; }

    /// <summary>Instrument name for the curation queue. Missing in older events.</summary>
    public string? InstrumentName { get; init; }
}

public sealed record DisputedClaim(
    string ClaimId,
    string SourceId,
    JsonElement Value);
