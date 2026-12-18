namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Publica um evento da <c>normalizer_outbox</c>. Entrega ao menos uma vez; o <see cref="IdentityOutboxMessage.EventId"/> deduplica.
/// </summary>
public interface IIdentityOutboxPublisher
{
    Task PublishAsync(IdentityOutboxMessage message, CancellationToken cancellationToken);
}
