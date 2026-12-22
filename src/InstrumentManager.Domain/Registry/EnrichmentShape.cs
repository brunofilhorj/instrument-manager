using System.Text.Json.Serialization;

namespace InstrumentManager.Domain.Registry;

/// <summary>How the items of an enrichment type behave over time.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EnrichmentShape>))]
public enum EnrichmentShape
{
    /// <summary>One current content per key; a new item replaces it.</summary>
    State,

    /// <summary>Each item is a fact of its own, such as a price.</summary>
    Series,

    /// <summary>One current content per key that ties instruments together.</summary>
    Links,
}
