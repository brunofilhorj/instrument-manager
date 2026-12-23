namespace InstrumentManager.Contracts;

/// <summary>An enrichment item took effect.</summary>
/// <param name="ItemId">Id of the item in the Enrichment host.</param>
/// <param name="Version">Version of the applied content; grows with each change of the same item key.</param>
/// <param name="Reasons">What the validation pointed out, when it was applied in spite of that.</param>
/// <param name="DecidedBy">Who approved it. Missing when the policy applied it.</param>
public sealed record EnrichmentApplied(
    string ItemId,
    string SourceId,
    string Type,
    int SchemaVersion,
    string ItemKey,
    EnrichmentOperation Operation,
    IReadOnlyList<string> InstrumentIds,
    long Version,
    DateTimeOffset ObservedAt,
    IReadOnlyList<string> Reasons,
    string? DecidedBy = null);
