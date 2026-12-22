using System.Diagnostics.Metrics;
using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Enrichment.Pipeline;

internal static class EnrichmentMetrics
{
    private static readonly Meter Meter = new("InstrumentManager.Enrichment");
    private static readonly Counter<long> Items = Meter.CreateCounter<long>(
        "enrichment.items",
        unit: "{item}",
        description: "Enrichment items by type, source and outcome.");

    public static void Record(EnrichmentItem item, string outcome) =>
        Items.Add(
            1,
            new KeyValuePair<string, object?>("enrichment.type", item.Type),
            new KeyValuePair<string, object?>("source.id", item.SourceId),
            new KeyValuePair<string, object?>("outcome", outcome));
}
