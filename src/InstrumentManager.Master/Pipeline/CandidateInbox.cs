using System.Threading.Channels;
using InstrumentManager.Contracts;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Fila em memória de <c>instrument.candidate</c> no processo do Master.
/// </summary>
public sealed class CandidateInbox
{
    private readonly Channel<EventEnvelope<InstrumentCandidate>> _channel =
        Channel.CreateUnbounded<EventEnvelope<InstrumentCandidate>>();

    public async Task SubmitAsync(
        EventEnvelope<InstrumentCandidate> candidate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        await _channel.Writer.WriteAsync(candidate, cancellationToken);
    }

    public IAsyncEnumerable<EventEnvelope<InstrumentCandidate>> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
