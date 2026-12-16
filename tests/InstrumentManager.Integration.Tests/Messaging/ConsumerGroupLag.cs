using Confluent.Kafka;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Espera um grupo de consumidores confirmar tudo o que já está no tópico: aí o teste sabe que o consumidor
/// processou (ou desviou para a DLQ) cada mensagem publicada até agora.
/// </summary>
internal static class ConsumerGroupLag
{
    public static async Task WaitUntilCaughtUpAsync(string bootstrapServers, string groupId, string topic, TimeSpan timeout)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrapServers }).Build();
        var partitions = admin.GetMetadata(topic, timeout).Topics.Single().Partitions
            .Select(partition => new TopicPartition(topic, partition.PartitionId))
            .ToList();
        using var observer = new ConsumerBuilder<Ignore, Ignore>(
            new ConsumerConfig { BootstrapServers = bootstrapServers, GroupId = groupId }).Build();

        var deadline = DateTime.UtcNow + timeout;
        while (!IsCaughtUp(observer, partitions))
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Grupo {groupId} não alcançou o fim de {topic} em {timeout}.");
            await Task.Delay(100);
        }
    }

    private static bool IsCaughtUp(IConsumer<Ignore, Ignore> observer, List<TopicPartition> partitions)
    {
        var committed = observer.Committed(partitions, TimeSpan.FromSeconds(5));
        return committed.All(position =>
        {
            var end = observer.QueryWatermarkOffsets(position.TopicPartition, TimeSpan.FromSeconds(5)).High;
            return end == 0 || position.Offset >= end;
        });
    }
}
