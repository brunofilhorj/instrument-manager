using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Messaging;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Publica a mensagem da outbox no tópico dela, com o <c>InstrumentId</c> (o <see cref="OutboxMessage.Subject"/>) como chave
/// de partição. O payload JSON volta a ser o record de Contracts do evento, e o serializador do Messaging o escreve em Avro.
/// Falha de entrega sobe: a mensagem continua na outbox e sai na próxima volta.
/// </summary>
public sealed class KafkaOutboxPublisher(IEventProducer<object> producer) : IOutboxPublisher
{
    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        return producer.ProduceAsync(message.Topic, message.Subject, ToEnvelope(message), cancellationToken);
    }

    private static EventEnvelope<object> ToEnvelope(OutboxMessage message) =>
        new(
            message.EventId,
            message.Type,
            message.SchemaVersion,
            message.Subject,
            message.OccurredAt,
            message.CorrelationId,
            message.CausationId,
            DataOf(message));

    private static object DataOf(OutboxMessage message) =>
        message.Payload.Deserialize(EventSchemas.ForEventType(message.Type).DataType)
        ?? throw new InvalidOperationException($"Payload vazio no evento {message.EventId}.");
}
