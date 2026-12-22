using System.Text.Json;

namespace InstrumentManager.Admin.Api.EventLog;

/// <summary>
/// One line of the event log as the API returns it. <see cref="Origin"/> is the Kafka topic or
/// <c>registry</c> for the Registry audit trail; <see cref="Actor"/> is only set for the latter.
/// </summary>
public sealed record EventLogEntry(
    string Id,
    string Origin,
    string Type,
    string Subject,
    DateTimeOffset OccurredAt,
    string? CorrelationId,
    string? Actor,
    JsonElement Payload);
