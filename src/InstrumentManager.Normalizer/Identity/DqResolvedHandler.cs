using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Normalizer.Identity;

/// <summary>
/// Consome <c>im.dq.v1</c>. Só <c>dq.resolved</c> de identidade muda os aliases; conflito e decisão de campo passam.
/// </summary>
public sealed class DqResolvedHandler(IdentityDecisionApplier applier) : IEventHandler<object>
{
    public Task HandleAsync(EventEnvelope<object> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data is not DqResolved resolved)
            return Task.CompletedTask;

        return applier.ApplyAsync(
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
