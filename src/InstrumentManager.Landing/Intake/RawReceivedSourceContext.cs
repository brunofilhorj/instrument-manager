using InstrumentManager.Contracts;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Sources;

namespace InstrumentManager.Landing.Intake;

/// <summary>
/// Contexto que o Landing entrega a uma fonte embutida no host: cada <see cref="RawEnvelope"/> vira
/// <c>raw.received</c> na inbox do Landing. O publish só retorna depois da gravação durável, então a fonte
/// grava o checkpoint apenas do que o Landing já guardou.
/// </summary>
public sealed class RawReceivedSourceContext(
    IRawReceivedInbox inbox,
    ICheckpointStore checkpoints,
    TimeProvider time) : ISourceContext
{
    public ICheckpointStore Checkpoints { get; } = checkpoints;

    public async ValueTask PublishAsync(RawEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var payload = envelope.Payload.ToArray();
        var received = new EventEnvelope<RawReceived>(
            Guid.CreateVersion7().ToString(),
            EventTypes.RawReceived,
            1,
            $"{envelope.SourceId}:{envelope.BatchId}",
            time.GetUtcNow(),
            envelope.BatchId,
            null,
            new RawReceived(
                envelope.SourceId,
                envelope.BatchId,
                envelope.Format,
                PayloadDigest.Sha256Hex(payload),
                payload,
                null));

        await inbox.PublishAsync(received, cancellationToken);
    }
}
