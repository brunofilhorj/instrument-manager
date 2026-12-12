using InstrumentManager.Contracts;

namespace InstrumentManager.Landing.Pipeline;

/// <summary>
/// Uma entrega de <c>raw.received</c>. O produtor espera <see cref="Completion"/>
/// para saber que pode confirmar a mensagem de origem.
/// </summary>
public sealed class RawReceivedDelivery
{
    private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public RawReceivedDelivery(EventEnvelope<RawReceived> envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        Envelope = envelope;
    }

    public EventEnvelope<RawReceived> Envelope { get; }

    public Task Completion => _completed.Task;

    public void Acknowledge() => _completed.TrySetResult();

    public void Fail(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        _completed.TrySetException(exception);
    }
}
