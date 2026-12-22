using System.Text.Json.Serialization;

namespace InstrumentManager.Domain.Registry;

/// <summary>What happens to an item once it is validated. In order, from the least to the most restrictive.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ApprovalMode>))]
public enum ApprovalMode
{
    /// <summary>Applies the valid ones and refuses the others. Nobody looks.</summary>
    Automatic,

    /// <summary>Applies the valid ones and asks about the suspect ones.</summary>
    ManualOnException,

    /// <summary>Asks about all of them.</summary>
    Manual,
}
