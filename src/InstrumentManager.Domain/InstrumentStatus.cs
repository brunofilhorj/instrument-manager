using System.Text.Json.Serialization;

namespace InstrumentManager.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<InstrumentStatus>))]
public enum InstrumentStatus
{
    Active,
    Suspended,
    Delisted,
    Pending,
}
