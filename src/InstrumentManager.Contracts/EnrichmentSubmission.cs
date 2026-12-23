using System.Text.Json;

namespace InstrumentManager.Contracts;

/// <summary>
/// The single input contract for enrichment, whatever the type and the producer. The item is identified by
/// (<paramref name="SourceId"/>, <paramref name="Type"/>, <paramref name="ItemKey"/>).
/// </summary>
/// <param name="SchemaVersion">Version of the payload schema registered for the type, not of this contract.</param>
/// <param name="ItemKey">Key of the item in the source.</param>
/// <param name="References">The instruments the item is about: none, one or many.</param>
/// <param name="Payload">Content of the type. JSON null is only valid on <see cref="EnrichmentOperation.Close"/>.</param>
public sealed record EnrichmentSubmission(
    string SourceId,
    string Type,
    int SchemaVersion,
    string ItemKey,
    EnrichmentOperation Operation,
    IReadOnlyList<EnrichmentReference> References,
    DateTimeOffset ObservedAt,
    JsonElement Payload);

/// <summary>An instrument the item cites, known only by its identifiers.</summary>
/// <param name="RefId">Key the payload uses to cite this reference, such as the leg of a product.</param>
/// <param name="Required">When false, the item goes on without the instrument if it is not found.</param>
public sealed record EnrichmentReference(
    string RefId,
    IReadOnlyList<EnrichmentIdentifier> Identifiers,
    bool Required);

/// <param name="Type">Identifier type by name, such as <c>TICKER</c> or <c>ISIN</c>.</param>
public sealed record EnrichmentIdentifier(string Type, string Value, string? Venue = null);
