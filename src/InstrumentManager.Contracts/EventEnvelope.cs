namespace InstrumentManager.Contracts;

public sealed record EventEnvelope<T>(
    string EventId,
    string Type,
    int SchemaVersion,
    string Subject,
    DateTimeOffset OccurredAt,
    string? CorrelationId,
    string? CausationId,
    T Data);
