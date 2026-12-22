using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Sdk.Enrichers;

/// <summary>What the validation may look at besides the item.</summary>
/// <param name="Current">The last item applied for the same key. It may be a <c>Close</c>.</param>
public sealed record EnrichmentContext(EnrichmentType Type, EnrichmentItem? Current, DateTimeOffset Now);
