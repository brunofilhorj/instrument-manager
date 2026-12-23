using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Enrichment.Pipeline;

/// <summary>Consumes <c>im.enrichment.received.v1</c>.</summary>
public sealed class EnrichmentReceivedHandler(EnrichmentPipeline pipeline) : IEventHandler<EnrichmentReceived>
{
    public Task HandleAsync(EventEnvelope<EnrichmentReceived> envelope, CancellationToken cancellationToken) =>
        pipeline.ReceiveAsync(envelope, cancellationToken);
}
