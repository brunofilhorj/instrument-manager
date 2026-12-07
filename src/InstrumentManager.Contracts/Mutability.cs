using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<Mutability>))]
public enum Mutability
{
    Mutable,
    ImmutableAfterIssue,
}
