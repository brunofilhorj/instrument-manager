using Confluent.Kafka;

namespace InstrumentManager.Messaging;

/// <summary>
/// Quanto há na DLQ de um tópico à espera de replay e há quanto tempo está lá a mensagem mais antiga.
/// "À espera" é o que está depois do offset que o <see cref="DeadLetterReplayer"/> já confirmou.
/// </summary>
public sealed record DeadLetterBacklogSnapshot(string Topic, long Pending, TimeSpan? OldestAge);

/// <summary>
/// Mede o <see cref="DeadLetterBacklogSnapshot"/> lendo os offsets do grupo de replay e as marcas d'água da DLQ.
/// </summary>
public sealed class DeadLetterBacklog(KafkaOptions kafka, TimeProvider time)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public DeadLetterBacklogSnapshot Measure(string topic)
    {
        var deadLetterTopic = DeadLetterTopic.For(topic);
        using var consumer = KafkaConsumers.Create(kafka, DeadLetterReplayer.GroupId);
        var committed = consumer.Committed(PartitionsOf(deadLetterTopic), Timeout);

        long pending = 0;
        DateTimeOffset? oldest = null;
        foreach (var position in committed)
        {
            var watermarks = consumer.QueryWatermarkOffsets(position.TopicPartition, Timeout);
            var first = position.Offset.Value >= watermarks.Low.Value ? position.Offset : watermarks.Low;
            if (first.Value >= watermarks.High.Value)
                continue;

            pending += watermarks.High.Value - first.Value;
            var writtenAt = TimestampAt(consumer, new TopicPartitionOffset(position.TopicPartition, first));
            oldest = oldest is null || writtenAt < oldest ? writtenAt : oldest;
        }

        return new DeadLetterBacklogSnapshot(topic, pending, time.GetUtcNow() - oldest);
    }

    private List<TopicPartition> PartitionsOf(string topic)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.BootstrapServers }).Build();
        return admin.GetMetadata(topic, Timeout).Topics.Single().Partitions
            .Select(partition => new TopicPartition(topic, partition.PartitionId))
            .ToList();
    }

    private static DateTimeOffset? TimestampAt(IConsumer<string, byte[]> consumer, TopicPartitionOffset position)
    {
        consumer.Assign(position);
        var message = consumer.Consume(Timeout);
        consumer.Unassign();
        return message?.Message.Timestamp.UtcDateTime;
    }
}
