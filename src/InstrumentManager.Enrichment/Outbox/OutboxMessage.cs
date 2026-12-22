using System.Text.Json;
using InstrumentManager.Contracts.Avro;

namespace InstrumentManager.Enrichment.Outbox;

/// <summary>A row of <c>enrichment_outbox</c>. Consumers drop repeated deliveries by <see cref="EventId"/>.</summary>
public sealed record OutboxMessage(
    long Sequence,
    string EventId,
    string Type,
    int SchemaVersion,
    string Subject,
    DateTimeOffset OccurredAt,
    string? CorrelationId,
    string? CausationId,
    JsonElement Payload,
    string? TraceParent)
{
    public string Topic => EventSchemas.TopicOf(Type);
}
