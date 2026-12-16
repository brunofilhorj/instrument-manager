using Confluent.Kafka;
using InstrumentManager.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace InstrumentManager.Messaging;

/// <summary>
/// Consome um tópico e entrega cada envelope ao <see cref="IEventHandler{TData}"/>, uma mensagem por vez.
/// O offset só é confirmado depois do processamento, então a entrega é ao menos uma vez.
/// Falha do handler é retentada com backoff; esgotada, ou se a mensagem nem desserializa, a mensagem vai
/// para a DLQ e o offset é confirmado, para que uma mensagem envenenada não trave a partição.
/// </summary>
public sealed class KafkaConsumerHost<TData>(
    KafkaOptions kafka,
    KafkaConsumerOptions options,
    IEventSerializer<TData> serializer,
    IEventHandler<TData> handler,
    DeadLetterPublisher deadLetters,
    ILogger<KafkaConsumerHost<TData>> logger) : BackgroundService
{
    private readonly ResiliencePipeline _retry = BuildRetry(options);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var consumer = BuildConsumer();
        consumer.Subscribe(options.Topic);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var result = TryConsume(consumer, stoppingToken);
                if (result is null)
                    continue;

                await ProcessAsync(result, stoppingToken);
                consumer.Commit(result);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Parada do host: a mensagem em andamento fica sem commit e volta na próxima subida.
        }
        finally
        {
            consumer.Close();
        }
    }

    /// <summary>
    /// Erro não fatal do broker (tópico ainda não criado, líder trocando) não derruba o consumidor: ele tenta de novo.
    /// </summary>
    private ConsumeResult<string, byte[]>? TryConsume(IConsumer<string, byte[]> consumer, CancellationToken stoppingToken)
    {
        try
        {
            return consumer.Consume(stoppingToken);
        }
        catch (ConsumeException exception) when (!exception.Error.IsFatal)
        {
            logger.LogWarning("Consumer of {Topic} got {Error}; retrying.", options.Topic, exception.Error.Reason);
            return null;
        }
    }

    private async Task ProcessAsync(ConsumeResult<string, byte[]> result, CancellationToken cancellationToken)
    {
        using var activity = MessagingTracing.StartConsume(result);
        var envelope = await TryDeserializeAsync(result, cancellationToken);
        if (envelope is null)
            return;

        try
        {
            await _retry.ExecuteAsync(
                async token => await handler.HandleAsync(envelope, token),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await DeadLetterAsync(result, exception, cancellationToken);
        }
    }

    /// <summary>
    /// Mensagem que não desserializa não melhora com retentativa: vai direto para a DLQ.
    /// </summary>
    private async Task<EventEnvelope<TData>?> TryDeserializeAsync(
        ConsumeResult<string, byte[]> result,
        CancellationToken cancellationToken)
    {
        try
        {
            return await serializer.DeserializeAsync(result.Message.Value, result.Topic);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await DeadLetterAsync(result, exception, cancellationToken);
            return null;
        }
    }

    private async Task DeadLetterAsync(
        ConsumeResult<string, byte[]> result,
        Exception exception,
        CancellationToken cancellationToken)
    {
        logger.LogError(
            exception,
            "Message {Topic}/{Partition}@{Offset} sent to the dead-letter topic.",
            result.Topic,
            result.Partition.Value,
            result.Offset.Value);
        await deadLetters.PublishAsync(result, $"{exception.GetType().Name}: {exception.Message}", cancellationToken);
    }

    private IConsumer<string, byte[]> BuildConsumer() =>
        new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            GroupId = options.GroupId,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
        }).Build();

    private static ResiliencePipeline BuildRetry(KafkaConsumerOptions options) =>
        new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = options.MaxRetryAttempts,
                Delay = options.RetryDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = new PredicateBuilder().Handle<Exception>(
                    exception => exception is not OperationCanceledException),
            })
            .Build();
}
