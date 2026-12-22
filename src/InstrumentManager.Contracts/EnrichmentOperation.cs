using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<EnrichmentOperation>))]
public enum EnrichmentOperation
{
    /// <summary>Creates the item or replaces its content.</summary>
    Upsert,

    /// <summary>Withdraws the item.</summary>
    Close,
}
