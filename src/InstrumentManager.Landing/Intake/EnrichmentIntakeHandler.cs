using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using InstrumentManager.Sources;

namespace InstrumentManager.Landing.Intake;

/// <summary>
/// Stores each <c>enrichment.submitted</c> of the inbound topic as one batch of the source that sent it. It only
/// returns after the batch is durable, and the consumer commits the offset after that. The same message delivered
/// again falls on the same batch.
/// </summary>
public sealed class EnrichmentIntakeHandler(RawReceivedSourceContext landing, TimeProvider time)
    : IEventHandler<EnrichmentSubmission>
{
    public async Task HandleAsync(EventEnvelope<EnrichmentSubmission> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Type != EventTypes.EnrichmentSubmitted || envelope.Data is null)
            throw new InvalidOperationException($"Event '{envelope.Type}' is not {EventTypes.EnrichmentSubmitted}.");
        if (string.IsNullOrWhiteSpace(envelope.EventId) || string.IsNullOrWhiteSpace(envelope.Data.SourceId))
            throw new InvalidOperationException("An enrichment submission needs an event id and a source id.");

        var payload = EnrichmentFormats.Write(envelope.Data);
        await landing.PublishAsync(
            new RawEnvelope(
                envelope.Data.SourceId.Trim(),
                PayloadDigest.BatchId(PayloadDigest.Sha256Hex(payload), envelope.EventId),
                EnrichmentFormats.Json,
                payload,
                time.GetUtcNow(),
                envelope.EventId,
                new Dictionary<string, string>()),
            cancellationToken);
    }
}
