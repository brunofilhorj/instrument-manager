using Confluent.Kafka;

namespace InstrumentManager.Messaging;

/// <summary>
/// Republica no tópico original o que está em <c>&lt;tópico&gt;.dlq</c> e ainda não foi reprocessado, com a chave, o valor
/// e os cabeçalhos originais (sem os <c>dlq-*</c>). O grupo <see cref="GroupId"/> guarda até onde a DLQ já foi
/// reprocessada: rodar de novo não republica o que já voltou. Se a mensagem falhar outra vez, ela volta para a DLQ.
/// </summary>
public sealed class DeadLetterReplayer(KafkaOptions kafka, IProducer<string, byte[]> producer)
{
    public const string GroupId = "im.dlq-replay";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    public async Task<int> ReplayAsync(string topic, CancellationToken cancellationToken)
    {
        using var consumer = KafkaConsumers.Create(kafka, GroupId, reportEndOfPartition: true);
        consumer.Subscribe(DeadLetterTopic.For(topic));

        var replayed = 0;
        var reachedEnd = new HashSet<TopicPartition>();
        var deadline = DateTime.UtcNow + MaxWait;
        while (!IsAtEnd(consumer, reachedEnd))
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"A DLQ de {topic} não chegou ao fim em {MaxWait}.");

            var result = consumer.Consume(PollInterval);
            if (result is null)
                continue;

            if (result.IsPartitionEOF)
            {
                reachedEnd.Add(result.TopicPartition);
                continue;
            }

            await producer.ProduceAsync(topic, Original(result.Message), cancellationToken);
            consumer.Commit(result);
            replayed++;
        }

        consumer.Close();
        return replayed;
    }

    private static bool IsAtEnd(IConsumer<string, byte[]> consumer, HashSet<TopicPartition> reachedEnd) =>
        consumer.Assignment.Count > 0 && consumer.Assignment.All(reachedEnd.Contains);

    private static Message<string, byte[]> Original(Message<string, byte[]> deadLetter)
    {
        var headers = new Headers();
        foreach (var header in deadLetter.Headers.Where(header => !header.Key.StartsWith(MessageHeaders.DeadLetterPrefix, StringComparison.Ordinal)))
            headers.Add(header.Key, header.GetValueBytes());

        return new Message<string, byte[]> { Key = deadLetter.Key, Value = deadLetter.Value, Headers = headers };
    }
}
