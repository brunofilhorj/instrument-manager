using System.Globalization;
using Confluent.Kafka;

namespace InstrumentManager.Messaging;

/// <summary>
/// Desvia uma mensagem que não pôde ser processada para <c>&lt;tópico&gt;.dlq</c>, com a chave, o valor e os cabeçalhos
/// originais, mais o motivo e a posição de origem (tópico, partição e offset) para o replay.
/// </summary>
public sealed class DeadLetterPublisher(IProducer<string, byte[]> producer)
{
    public async Task PublishAsync(
        ConsumeResult<string, byte[]> failed,
        string reason,
        CancellationToken cancellationToken)
    {
        var headers = failed.Message.Headers.Copy();
        headers.AddString(MessageHeaders.DeadLetterReason, reason);
        headers.AddString(MessageHeaders.DeadLetterTopic, failed.Topic);
        headers.AddString(MessageHeaders.DeadLetterPartition, failed.Partition.Value.ToString(CultureInfo.InvariantCulture));
        headers.AddString(MessageHeaders.DeadLetterOffset, failed.Offset.Value.ToString(CultureInfo.InvariantCulture));

        var message = new Message<string, byte[]>
        {
            Key = failed.Message.Key,
            Value = failed.Message.Value,
            Headers = headers,
        };
        await producer.ProduceAsync(DeadLetterTopic.For(failed.Topic), message, cancellationToken);
    }
}
