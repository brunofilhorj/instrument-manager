using InstrumentManager.Contracts;

namespace InstrumentManager.Landing.Pipeline;

/// <summary>
/// Fila de <c>raw.received</c>. Publicar só termina depois do ack,
/// e o ack só acontece com o lote já durável e o <c>raw.stored</c> emitido.
/// </summary>
public interface IRawReceivedInbox
{
    ValueTask PublishAsync(EventEnvelope<RawReceived> received, CancellationToken cancellationToken);

    IAsyncEnumerable<RawReceivedDelivery> ReadAllAsync(CancellationToken cancellationToken);
}
