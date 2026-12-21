using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Consome <c>im.dq.v1</c>. Só <c>dq.resolved</c> de campo muda o cadastro; conflito e divergência Shadow
/// foram produzidos pelo próprio Master e passam. A reentrega do mesmo <c>EventId</c> não grava de novo.
/// </summary>
public sealed class DqResolvedHandler(CandidateApplier applier) : IEventHandler<object>
{
    public Task HandleAsync(EventEnvelope<object> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data is not DqResolved resolved)
            return Task.CompletedTask;

        return applier.ApplyResolvedAsync(
            new EventEnvelope<DqResolved>(
                envelope.EventId,
                envelope.Type,
                envelope.SchemaVersion,
                envelope.Subject,
                envelope.OccurredAt,
                envelope.CorrelationId,
                envelope.CausationId,
                resolved),
            cancellationToken);
    }
}
