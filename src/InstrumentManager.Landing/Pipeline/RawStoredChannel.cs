using System.Threading.Channels;
using InstrumentManager.Contracts;

namespace InstrumentManager.Landing.Pipeline;

/// <summary>
/// Canal em memória de <c>raw.stored</c> para o Normalizer no mesmo processo.
/// </summary>
public sealed class RawStoredChannel : IRawStoredPublisher
{
    private readonly Channel<EventEnvelope<RawStored>> _channel =
        Channel.CreateUnbounded<EventEnvelope<RawStored>>();

    public async Task PublishAsync(EventEnvelope<RawStored> stored, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stored);
        await _channel.Writer.WriteAsync(stored, cancellationToken);
    }

    public IAsyncEnumerable<EventEnvelope<RawStored>> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
