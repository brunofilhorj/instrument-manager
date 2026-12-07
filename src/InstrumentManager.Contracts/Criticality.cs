using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<Criticality>))]
public enum Criticality
{
    Critical,
    Normal,
    Low,
}
