namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Publica um evento da outbox. Entrega ao menos uma vez; o <see cref="OutboxMessage.EventId"/> é a chave de deduplicação.
/// </summary>
public interface IOutboxPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken);
}
