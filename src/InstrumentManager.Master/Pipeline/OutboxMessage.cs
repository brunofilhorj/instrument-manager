using System.Text.Json;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Contrato publicado a partir da outbox. O consumidor deduplica por <see cref="EventId"/>.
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
    JsonElement Payload)
{
    public string EventId { get; } = Required(EventId, nameof(EventId));

    public string Type { get; } = Required(Type, nameof(Type));

    public string Subject { get; } = Required(Subject, nameof(Subject));

    public string Topic { get; } = Required(Topic, nameof(Topic));

    private static string Required(string value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{name} vazio.", name)
            : value;
}
