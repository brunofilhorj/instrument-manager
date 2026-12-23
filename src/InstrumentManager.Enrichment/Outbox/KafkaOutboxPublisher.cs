using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Messaging;

namespace InstrumentManager.Enrichment.Outbox;

/// <summary>Publishes in the topic of the event, keyed by the subject.</summary>
public sealed class KafkaOutboxPublisher(IEventProducer<object> producer) : IOutboxPublisher
{
    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var data = message.Payload.Deserialize(EventSchemas.ForEventType(message.Type).DataType)
            ?? throw new InvalidOperationException($"Event {message.EventId} has no payload.");
        return producer.ProduceAsync(
            message.Topic,
            message.Subject,
            new EventEnvelope<object>(
                message.EventId,
                message.Type,
                message.SchemaVersion,
                message.Subject,
                message.OccurredAt,
                message.CorrelationId,
                message.CausationId,
                data),
            cancellationToken);
    }
}
