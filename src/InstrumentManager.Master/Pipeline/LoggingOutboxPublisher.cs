using System.Text.Json;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Canal mínimo de dev quando o Kafka está desligado. O log carrega o envelope, inclusive o EventId.
/// </summary>
public sealed class LoggingOutboxPublisher(ILogger<LoggingOutboxPublisher> logger) : IOutboxPublisher
{
    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        logger.LogInformation(
            "Outbox {EventId} {Type} subject {Subject} topic {Topic} envelope {Envelope}",
            message.EventId,
            message.Type,
            message.Subject,
            message.Topic,
            JsonSerializer.Serialize(message));
        return Task.CompletedTask;
    }
}
