namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Canal de desenvolvimento quando o Kafka está desligado: o evento vai para o log estruturado.
/// </summary>
public sealed class LoggingIdentityOutboxPublisher(ILogger<LoggingIdentityOutboxPublisher> logger) : IIdentityOutboxPublisher
{
    public Task PublishAsync(IdentityOutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        logger.LogInformation(
            "Normalizer outbox {EventId} {Type} key {Subject} topic {Topic} payload {Payload}",
            message.EventId,
            message.Type,
            message.Subject,
            message.Topic,
            message.Payload.GetRawText());
        return Task.CompletedTask;
    }
}
