using System.Text.Json.Serialization;

namespace InstrumentManager.Quality.Issues;

[JsonConverter(typeof(JsonStringEnumConverter<IssueStatus>))]
public enum IssueStatus
{
    Open,
    Assigned,
    Resolved,
    Dismissed,
}
