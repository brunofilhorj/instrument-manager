using System.Text.Json.Serialization;

namespace InstrumentManager.Domain.Registry;

[JsonConverter(typeof(JsonStringEnumConverter<EnrichmentDestination>))]
public enum EnrichmentDestination
{
    /// <summary>Stays beside the instrument and is read with <c>include=</c>.</summary>
    Facet,

    /// <summary>Becomes claims and competes in the survivorship.</summary>
    Claims,
}
