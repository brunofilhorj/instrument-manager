namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Esqueleto do produtor Kafka. Na Fase 0 o canal efetivo em dev é o log.
/// </summary>
public sealed class KafkaOutboxPublisher : IOutboxPublisher
{
    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        throw new NotSupportedException(
            $"Kafka do Master não publica na Fase 0. Evento {message.EventId} permanece na outbox.");
    }
}
