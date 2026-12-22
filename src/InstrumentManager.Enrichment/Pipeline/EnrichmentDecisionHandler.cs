using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Enrichment.Pipeline;

/// <summary>Consumes <c>im.dq.v1</c>. Only the decisions about enrichment items matter here.</summary>
public sealed class EnrichmentDecisionHandler(EnrichmentPipeline pipeline) : IEventHandler<object>
{
    public Task HandleAsync(EventEnvelope<object> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data is not DqResolved { Category: DqCategory.EnrichmentApproval } resolved)
            return Task.CompletedTask;

        return pipeline.DecideAsync(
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
