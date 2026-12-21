using System.Text.Json;

namespace InstrumentManager.Quality.Outbox;

/// <summary>
/// Linha da <c>quality_outbox</c>. O <see cref="Payload"/> é o record de Contracts. O consumidor deduplica por <see cref="EventId"/>.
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
