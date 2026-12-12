using System.Threading.Channels;
using InstrumentManager.Contracts;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Fila em memória de <c>instrument.candidate</c>. O Master, na Fase 0, lê daqui no mesmo processo.
/// </summary>
public sealed class CandidateChannel : ICandidatePublisher
{
    private readonly Channel<EventEnvelope<InstrumentCandidate>> _channel =
        Channel.CreateUnbounded<EventEnvelope<InstrumentCandidate>>();

    public async Task PublishAsync(EventEnvelope<InstrumentCandidate> candidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        await _channel.Writer.WriteAsync(candidate, cancellationToken);
    }

    public bool TryRead(out EventEnvelope<InstrumentCandidate>? candidate) =>
        _channel.Reader.TryRead(out candidate);

    public IAsyncEnumerable<EventEnvelope<InstrumentCandidate>> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
