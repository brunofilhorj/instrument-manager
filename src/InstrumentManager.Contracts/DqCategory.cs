using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<DqCategory>))]
public enum DqCategory
{
    Field,
    Identity,
    SourceFreshness,

    /// <summary>An enrichment item waits for approval.</summary>
    EnrichmentApproval,

    /// <summary>The instrument an item cites did not show up in time.</summary>
    PendingReference,
}
