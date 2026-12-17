using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Messaging;

namespace InstrumentManager.Admin.Api.Outbox;

/// <summary>
/// Publica no tópico da mensagem com o <see cref="OutboxMessage.Subject"/> (chave do item) como chave, para a compactação
/// guardar a versão vigente de cada item. O payload volta a ser o record de Contracts e o Messaging o escreve em Avro.
/// Falha de entrega sobe: a linha continua pendente e sai na próxima volta.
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
