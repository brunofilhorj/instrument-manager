namespace InstrumentManager.Enrichment.Outbox;

/// <summary>For development without Kafka: the event goes to the log, without its content.</summary>
public sealed class LoggingOutboxPublisher(ILogger<LoggingOutboxPublisher> logger) : IOutboxPublisher
{
    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        logger.LogInformation(
            "Enrichment outbox {EventId} {Type} key {Subject} topic {Topic}",
            message.EventId,
            message.Type,
            message.Subject,
            message.Topic);
        return Task.CompletedTask;
    }
}
