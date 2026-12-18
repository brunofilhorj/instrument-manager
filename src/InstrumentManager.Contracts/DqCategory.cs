using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<DqCategory>))]
public enum DqCategory
{
    Field,
    Identity,
    SourceFreshness,
}
