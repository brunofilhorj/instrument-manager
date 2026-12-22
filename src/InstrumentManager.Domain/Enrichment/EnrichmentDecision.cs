namespace InstrumentManager.Domain.Enrichment;

/// <param name="Action">What to do with the item.</param>
/// <param name="Expected">What an Active source would get. It differs from the action only in Shadow and Off.</param>
public sealed record EnrichmentDecision(EnrichmentAction Action, EnrichmentAction Expected);
