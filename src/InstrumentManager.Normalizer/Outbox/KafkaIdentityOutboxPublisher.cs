using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Messaging;

namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Publica no <c>im.dq.v1</c> com o instrumento (o <see cref="IdentityOutboxMessage.Subject"/>) como chave.
/// Falha de entrega sobe: a linha continua pendente e sai na próxima volta.
/// </summary>
public sealed class KafkaIdentityOutboxPublisher(IEventProducer<object> producer) : IIdentityOutboxPublisher
{
    public Task PublishAsync(IdentityOutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        return producer.ProduceAsync(message.Topic, message.Subject, ToEnvelope(message), cancellationToken);
    }

    private static EventEnvelope<object> ToEnvelope(IdentityOutboxMessage message) =>
        new(
            message.EventId,
            message.Type,
            message.SchemaVersion,
            message.Subject,
            message.OccurredAt,
            message.CorrelationId,
            message.CausationId,
            DataOf(message));

    private static object DataOf(IdentityOutboxMessage message) =>
        message.Payload.Deserialize(EventSchemas.ForEventType(message.Type).DataType)
        ?? throw new InvalidOperationException($"Payload vazio no evento {message.EventId}.");
}
