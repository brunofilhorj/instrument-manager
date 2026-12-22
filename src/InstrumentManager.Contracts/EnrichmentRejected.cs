namespace InstrumentManager.Contracts;

/// <summary>An enrichment item was refused, by the validation, by the policy or by a person.</summary>
/// <param name="ItemId">Id of the item in the Enrichment host.</param>
/// <param name="DecidedBy">Who declined it. Missing when nobody looked at it.</param>
public sealed record EnrichmentRejected(
    string ItemId,
    string SourceId,
    string Type,
    int SchemaVersion,
    string ItemKey,
    EnrichmentOperation Operation,
    IReadOnlyList<string> InstrumentIds,
    DateTimeOffset ObservedAt,
    IReadOnlyList<string> Reasons,
    string? DecidedBy = null);
