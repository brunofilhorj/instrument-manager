using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Messaging;

/// <summary>
/// Devolve o endereço inicial a um cliente Kafka que ficou sem nenhum broker conhecido. Contorna um defeito do
/// librdkafka (https://github.com/confluentinc/librdkafka/issues/5301): um broker que está desligando pode responder
/// que o cluster não tem brokers; o cliente esquece todos, às vezes cancela a própria reconexão e para para sempre,
/// sem erro nem log. O cliente é o mesmo antes e depois, então o que estava na fila do produtor não se perde nem duplica.
/// Remova quando o librdkafka corrigir o defeito.
/// </summary>
public sealed class BrokerlessClientWatchdog
{
    /// <summary>Intervalo das estatísticas que o cliente entrega ao vigia.</summary>
    public static readonly TimeSpan StatisticsInterval = TimeSpan.FromSeconds(5);

    /// <summary>Folga para o próprio cliente se recuperar, o que é o caso comum.</summary>
    public static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromSeconds(30);

    private readonly string _bootstrapServers;
    private readonly string _client;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly TimeSpan _gracePeriod;
    private DateTimeOffset? _brokerlessSince;

    /// <param name="client">Nome do cliente no log e na métrica: <c>grupo:tópico</c> do consumidor ou <c>producer</c>.</param>
    public BrokerlessClientWatchdog(
        KafkaOptions kafka,
        string client,
        ILogger logger,
        TimeProvider time,
        TimeSpan? gracePeriod = null)
    {
        _bootstrapServers = kafka.BootstrapServers;
        _client = client;
        _logger = logger;
        _time = time;
        _gracePeriod = gracePeriod ?? DefaultGracePeriod;
    }

    /// <summary>
    /// Recebe as estatísticas do cliente. O librdkafka entrega uma de cada vez, por isso não há trava aqui.
    /// </summary>
    public void Inspect(IClient client, string statistics)
    {
        if (KnowsAnyBroker(statistics))
        {
            _brokerlessSince = null;
            return;
        }

        var now = _time.GetUtcNow();
        _brokerlessSince ??= now;
        var elapsed = now - _brokerlessSince.Value;
        if (elapsed < _gracePeriod)
            return;

        client.AddBrokers(_bootstrapServers);
        _brokerlessSince = null;
        MessagingMetrics.RecordBrokersRestored(_client);
        _logger.LogWarning(
            "Kafka client {Client} knew no broker for {Elapsed}; bootstrap servers restored.",
            _client,
            elapsed);
    }

    /// <summary>
    /// Broker aprendido ou do bootstrap conta mesmo desconectado: com um endereço, o cliente tenta de novo sozinho.
    /// O coordenador do grupo (origem <c>logical</c>) não conta, porque só aponta para um dos outros.
    /// </summary>
    private static bool KnowsAnyBroker(string statistics)
    {
        using var document = JsonDocument.Parse(statistics);
        return document.RootElement.GetProperty("brokers").EnumerateObject()
            .Any(broker => broker.Value.GetProperty("source").GetString() is "learned" or "configured");
    }
}
