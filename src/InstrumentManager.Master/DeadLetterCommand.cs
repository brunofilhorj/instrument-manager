using InstrumentManager.Messaging;

namespace InstrumentManager.Master;

/// <summary>
/// Reprocessa a DLQ de um tópico que o Master consome: republica no tópico original o que ainda não voltou.
/// </summary>
public static class DeadLetterCommand
{
    public const string Help =
        """
        dlq — Reprocessa a dead-letter de um tópico consumido pelo Master.

        Republica no tópico original as mensagens de <tópico>.dlq que ainda não foram reprocessadas,
        com a chave e os cabeçalhos originais. Rodar de novo não republica o que já voltou.
        Corrija a causa antes: a mensagem que falhar outra vez volta para a DLQ.

        Uso:
          dlq replay <tópico>
          dlq --help

        Exemplo:
          dlq replay im.instrument.candidate.v1

        Configuração: Master:Kafka:BootstrapServers.
        """;

    public static async Task<int> ExecuteAsync(
        string[] args,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);

        if (args is ["--help" or "-h"])
        {
            Console.WriteLine(Help);
            return 0;
        }

        if (args is not ["replay", var topic] || string.IsNullOrWhiteSpace(topic))
        {
            Console.Error.WriteLine(Help);
            return 1;
        }

        var kafka = KafkaOptions.From(configuration.GetSection("Master:Kafka"));
        using var producer = MessagingServiceCollectionExtensions.BuildProducer(kafka);
        var replayed = await new DeadLetterReplayer(kafka, producer).ReplayAsync(topic, cancellationToken);
        Console.WriteLine($"{replayed} mensagem(ns) de {DeadLetterTopic.For(topic)} republicada(s) em {topic}.");
        return 0;
    }
}
