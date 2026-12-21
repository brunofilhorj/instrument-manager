using System.Text.Json;

namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Linha da <c>normalizer_outbox</c>. O consumidor deduplica por <see cref="EventId"/>.
/// </summary>
public sealed record IdentityOutboxMessage(
    string EventId,
    string Type,
    int SchemaVersion,
    string Subject,
    DateTimeOffset OccurredAt,
    string? CorrelationId,
    string? CausationId,
    string Topic,
    JsonElement Payload);
