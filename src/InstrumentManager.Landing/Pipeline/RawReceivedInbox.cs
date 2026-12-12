using System.Threading.Channels;
using InstrumentManager.Contracts;

namespace InstrumentManager.Landing.Pipeline;

/// <summary>
/// Fila em memória da Fase 0. Kafka continua opcional; o contrato de ack é o mesmo.
/// </summary>
public sealed class RawReceivedInbox : IRawReceivedInbox
{
    private readonly Channel<RawReceivedDelivery> _channel = Channel.CreateUnbounded<RawReceivedDelivery>();

    public async ValueTask PublishAsync(EventEnvelope<RawReceived> received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        var delivery = new RawReceivedDelivery(received);
        await _channel.Writer.WriteAsync(delivery, cancellationToken);
        await delivery.Completion.WaitAsync(cancellationToken);
    }

    public IAsyncEnumerable<RawReceivedDelivery> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
