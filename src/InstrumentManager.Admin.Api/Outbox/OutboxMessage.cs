using System.Text.Json;

namespace InstrumentManager.Admin.Api.Outbox;

/// <summary>
/// Linha da <c>admin_outbox</c>: o envelope do evento, o tópico e o record de Contracts em JSON no
/// <see cref="Payload"/>. O consumidor deduplica por <see cref="EventId"/>.
/// </summary>
public sealed record OutboxMessage(
    string EventId,
    string Type,
    int SchemaVersion,
    string Subject,
    DateTimeOffset OccurredAt,
    string? CorrelationId,
    string? CausationId,
    string Topic,
    JsonElement Payload);
