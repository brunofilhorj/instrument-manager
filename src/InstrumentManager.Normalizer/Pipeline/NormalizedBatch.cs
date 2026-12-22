using InstrumentManager.Contracts;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Result of normalizing one batch: the candidates published and the summary that goes out with the ack.
/// </summary>
public sealed record NormalizedBatch(
    IReadOnlyList<EventEnvelope<InstrumentCandidate>> Candidates,
    IngestBatchNormalized Summary);
