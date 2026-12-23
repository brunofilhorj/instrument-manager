using InstrumentManager.Domain.Enrichment;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Enrichment.Pipeline;

/// <summary>An item as kept in <c>enrichment_item</c>: its content, where it is and why.</summary>
/// <param name="Expected">What an Active source would get.</param>
/// <param name="PolicyVersion">Version of the policy in the Registry. Missing when no policy covers the type.</param>
/// <param name="Version">Grows with each item applied to the key. Only an applied item has it.</param>
public sealed record StoredItem(
    EnrichmentItem Item,
    string ContentHash,
    SourceMode Mode,
    EnrichmentState State,
    EnrichmentValidity Validity,
    EnrichmentAction Expected,
    IReadOnlyList<string> Reasons,
    ApprovalMode Approval,
    int? PolicyVersion,
    string? BatchId,
    string CauseEventId,
    long? Version = null,
    string? DecidedBy = null,
    DateTimeOffset? DecidedAt = null);

/// <summary>The items of a key that a new one is compared with.</summary>
/// <param name="Applied">The one in effect.</param>
/// <param name="Declined">The last one a person refused.</param>
public sealed record KeyHistory(StoredItem? Applied, StoredItem? Pending, StoredItem? Declined);
