using System.Diagnostics.Metrics;

namespace InstrumentManager.Messaging;

/// <summary>
/// Vazão do Kafka por tópico, para o painel de Kafka e DLQ (decisão 23): mensagens publicadas, consumidas
/// (processadas com sucesso) e desviadas para a DLQ. O tamanho e a idade da DLQ ficam no <see cref="DeadLetterMonitor"/>.
/// </summary>
public static class MessagingMetrics
{
    private static readonly Meter Meter = new(DeadLetterMonitor.MeterName);

    private static readonly Counter<long> Published = Meter.CreateCounter<long>(
        "im.messaging.published", unit: "{message}", description: "Messages published to Kafka.");

    private static readonly Counter<long> Consumed = Meter.CreateCounter<long>(
        "im.messaging.consumed", unit: "{message}", description: "Kafka messages handled successfully.");

    private static readonly Counter<long> DeadLettered = Meter.CreateCounter<long>(
        "im.messaging.dead_lettered", unit: "{message}", description: "Kafka messages diverted to the dead-letter topic.");

    public static void RecordPublished(string topic) => Published.Add(1, Topic(topic));

    public static void RecordConsumed(string topic) => Consumed.Add(1, Topic(topic));

    public static void RecordDeadLettered(string topic) => DeadLettered.Add(1, Topic(topic));

    private static KeyValuePair<string, object?> Topic(string topic) => new("topic", topic);
}
