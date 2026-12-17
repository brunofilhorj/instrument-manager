using System.Collections.Concurrent;
using Confluent.Kafka;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Guarda o que processou. Pode falhar as primeiras tentativas (falha transitória) ou sempre num subject (mensagem envenenada).
/// </summary>
internal sealed class RecordingHandler(int failuresBeforeSuccess = 0, string? failingSubject = null)
    : IEventHandler<InstrumentStatusChanged>
{
    public const string FailureMessage = "handler failure for test";

    private readonly ConcurrentQueue<EventEnvelope<InstrumentStatusChanged>> _handled = new();
    private int _attempts;

    public IReadOnlyCollection<EventEnvelope<InstrumentStatusChanged>> Handled => _handled;

    public int Attempts => _attempts;

    public Task HandleAsync(EventEnvelope<InstrumentStatusChanged> envelope, CancellationToken cancellationToken)
    {
        var attempt = Interlocked.Increment(ref _attempts);
        if (attempt <= failuresBeforeSuccess || envelope.Subject == failingSubject)
            throw new InvalidOperationException(FailureMessage);

        _handled.Enqueue(envelope);
        return Task.CompletedTask;
    }

    public async Task WaitForAsync(int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (_handled.Count < count)
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Handler processed {_handled.Count} of {count} messages.");
            await Task.Delay(50);
        }
    }
}

/// <summary>
/// Começa a processar e não termina até o host parar: simula uma queda no meio do processamento.
/// </summary>
internal sealed class BlockingHandler : IEventHandler<InstrumentStatusChanged>
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task HandleAsync(EventEnvelope<InstrumentStatusChanged> envelope, CancellationToken cancellationToken)
    {
        Started.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }
}

/// <summary>
/// Consumidor em execução num teste: parar o host fecha o consumidor e libera o produtor da DLQ.
/// </summary>
internal sealed class RunningConsumer(KafkaConsumerHost<InstrumentStatusChanged> host, IProducer<string, byte[]> producer)
    : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await host.StopAsync(CancellationToken.None);
        host.Dispose();
        producer.Dispose();
    }
}
