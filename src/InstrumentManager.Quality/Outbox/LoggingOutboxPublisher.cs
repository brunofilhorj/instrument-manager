namespace InstrumentManager.Quality.Outbox;

/// <summary>Canal de desenvolvimento quando o Kafka está desligado: o evento vai para o log estruturado.</summary>
public sealed class LoggingOutboxPublisher(ILogger<LoggingOutboxPublisher> logger) : IOutboxPublisher
{
    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        logger.LogInformation(
            "Quality outbox {EventId} {Type} key {Subject} topic {Topic} payload {Payload}",
            message.EventId,
            message.Type,
            message.Subject,
            message.Topic,
            message.Payload.GetRawText());
        return Task.CompletedTask;
    }
}
