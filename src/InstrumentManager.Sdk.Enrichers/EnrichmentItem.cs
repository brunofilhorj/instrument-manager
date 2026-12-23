using System.Text.Json;
using InstrumentManager.Contracts;

namespace InstrumentManager.Sdk.Enrichers;

/// <summary>One item of enrichment, with its references already resolved.</summary>
public sealed record EnrichmentItem(
    Guid ItemId,
    string SourceId,
    string Type,
    int SchemaVersion,
    string ItemKey,
    EnrichmentOperation Operation,
    IReadOnlyList<ResolvedReference> References,
    DateTimeOffset ObservedAt,
    JsonElement Payload,
    DateTimeOffset ReceivedAt)
{
    /// <summary>What identifies the item in the pipeline. A new item of the same key follows the previous one.</summary>
    public string Key => $"{SourceId}:{Type}:{ItemKey}";

    /// <summary>The instruments found, each one once.</summary>
    public IReadOnlyList<string> InstrumentIds =>
        References.Select(reference => reference.InstrumentId).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
}
