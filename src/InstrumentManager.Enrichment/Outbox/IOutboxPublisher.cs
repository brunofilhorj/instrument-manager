namespace InstrumentManager.Enrichment.Outbox;

/// <summary>Delivers an event of the outbox at least once. A failure goes up, and the row stays pending.</summary>
public interface IOutboxPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken);
}
