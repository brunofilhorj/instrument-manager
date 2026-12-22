using System.Text.Json;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>Content of an enrichment type for the instrument, as one source sent it.</summary>
/// <param name="ItemKey">Key of the item in the source. A source may have several of the same type.</param>
/// <param name="Version">Grows with each change of the item.</param>
/// <param name="SchemaVersion">Version of the schema that <paramref name="Payload"/> follows.</param>
public sealed record EnrichmentView(
    string SourceId,
    string ItemKey,
    DateTimeOffset ObservedAt,
    long Version,
    int SchemaVersion,
    JsonElement Payload);
