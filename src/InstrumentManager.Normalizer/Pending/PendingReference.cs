using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Normalizer.Identity;

namespace InstrumentManager.Normalizer.Pending;

/// <summary>What identifies an item that waits: there is only one row for each.</summary>
/// <param name="ItemType">The enrichment type, or <see cref="Candidate"/>.</param>
public sealed record PendingKey(string SourceId, string ItemType, string ItemKey)
{
    /// <summary>It cannot be the name of an enrichment type, which has no dots.</summary>
    public const string Candidate = EventTypes.InstrumentCandidate;

    public override string ToString() => $"{SourceId}:{ItemType}:{ItemKey}";
}

/// <summary>An item to hold until the instrument it cites exists.</summary>
/// <param name="Missing">The identifiers that matched nothing. A new alias equal to one of them wakes the item up.</param>
/// <param name="Required">False when the item already went on without the instrument.</param>
/// <param name="Payload">A <see cref="HeldEnrichment"/> or a <see cref="HeldCandidate"/>, by the type in the key.</param>
public sealed record PendingItem(
    PendingKey Key,
    IReadOnlyList<NormalizedIdentifier> Missing,
    DateTimeOffset ObservedAt,
    bool Required,
    InstrumentKind? Kind,
    object Payload);

public sealed record HeldEnrichment(string BatchId, int Position, EnrichmentSubmission Submission);

public sealed record HeldCandidate(string BatchId, IdentityRequest Request, EventEnvelope<InstrumentCandidate> Candidate);

/// <summary>A row of <c>pending_references</c> due for another try.</summary>
/// <param name="Marks">How many times a new alias matched it, as read. A later mark keeps the row due.</param>
public sealed record PendingReference(
    Guid PendingId,
    PendingKey Key,
    IReadOnlyList<NormalizedIdentifier> Missing,
    bool Required,
    InstrumentKind? Kind,
    string Payload,
    DateTimeOffset RecordedAt,
    DateTimeOffset ExpiresAt,
    long Marks,
    string? TraceParent);
