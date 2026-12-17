namespace InstrumentManager.Admin.Api.Outbox;

/// <summary>
/// Publica um evento da <c>admin_outbox</c>. Entrega ao menos uma vez; o <see cref="OutboxMessage.EventId"/> é a chave de deduplicação.
/// </summary>
public interface IOutboxPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken);
}
