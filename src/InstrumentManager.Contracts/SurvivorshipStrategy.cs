using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<SurvivorshipStrategy>))]
public enum SurvivorshipStrategy
{
    PriorityThenFreshness,
    LatestWins,
    Consensus,
    ManualOnly,
}
