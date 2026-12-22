using System.Text.Json;

namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Linha da <c>normalizer_outbox</c>. O consumidor deduplica por <see cref="EventId"/>.
/// <see cref="TraceParent"/> é o contexto do span que gravou a linha; a publicação continua o trace dele.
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
    JsonElement Payload,
    string? TraceParent = null);
