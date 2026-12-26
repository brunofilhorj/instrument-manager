using System.Text.Json;
using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

/// <summary>
/// Conflict that asks for curation. <paramref name="InstrumentName"/> feeds the curation queue and is missing
/// when the quarantine has no instrument. <paramref name="EnrichmentItemId"/> is the item waiting for approval.
/// <paramref name="CanCreateInstrument"/> tells that the quarantined line may be an instrument of its own.
/// <paramref name="Incoming"/> is what the source sent in an identity conflict, an <see cref="IdentityParty"/> as JSON.
/// <paramref name="QuarantineId"/> is the quarantined line of an identity conflict.
/// </summary>
public sealed record DqConflictDetected(
    string InstrumentId,
    string Path,
    IReadOnlyList<DisputedClaim> Claims,
    string Reason,
    [property: JsonRequired] DqCategory Category,
    Criticality? Criticality = null,
    string? InstrumentKind = null,
    string? InstrumentName = null,
    string? EnrichmentItemId = null,
    bool CanCreateInstrument = false,
    JsonElement? Incoming = null,
    string? QuarantineId = null)
{
    /// <summary>Path of an identity conflict. It is not a field path.</summary>
    public const string IdentityPath = "identity";

    /// <summary>Path of an item whose instrument did not show up in time. It is not a field path.</summary>
    public const string PendingReferencePath = "pendingReference";
}

public sealed record DisputedClaim(
    string ClaimId,
    string SourceId,
    JsonElement Value);
