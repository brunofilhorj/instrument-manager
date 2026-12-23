using System.Text.Json;

namespace InstrumentManager.Contracts;

/// <summary>
/// An item with its references resolved, from the Normalizer to the Enrichment host. Internal.
/// </summary>
/// <param name="Mode">Mode of the source for the type, as in <see cref="CandidateClaim"/>: <c>Active</c> or <c>Shadow</c>.</param>
public sealed record EnrichmentReceived(
    string SourceId,
    string Type,
    int SchemaVersion,
    string ItemKey,
    EnrichmentOperation Operation,
    string Mode,
    IReadOnlyList<ResolvedReference> References,
    DateTimeOffset ObservedAt,
    JsonElement Payload);

/// <param name="InstrumentId">Missing while an optional reference has no instrument.</param>
/// <param name="InstrumentKind">Class of the instrument, which the approval policy may depend on.</param>
public sealed record ResolvedReference(
    string RefId,
    bool Required,
    string? InstrumentId,
    string? InstrumentKind);
