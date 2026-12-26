using System.Text.Json;
using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

/// <param name="EnrichmentItemId">The item the curator saw, so that a decision about a replaced item is refused.</param>
/// <param name="Reason">Why the curator refused the item.</param>
/// <param name="QuarantineId">The quarantined line the curator saw: the identity decision applies to it only.</param>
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
    string? EnrichmentItemId = null,
    string? Reason = null,
    string? QuarantineId = null)
{
    /// <summary>The quarantined line belongs to the target instrument, and so does its ticker.</summary>
    public const string AssignInstrument = "AssignInstrument";

    /// <summary>The quarantined line is an instrument of its own: the next batch of the source creates it.</summary>
    public const string CreateInstrument = "CreateInstrument";

    /// <summary>The enrichment item takes effect.</summary>
    public const string Approve = "Approve";

    /// <summary>The enrichment item is refused, with a <see cref="Reason"/>.</summary>
    public const string Decline = "Decline";
}
