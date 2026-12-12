using InstrumentManager.Contracts;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Publica <c>instrument.candidate</c>. Em dev o transporte é um canal em memória.
/// </summary>
public interface ICandidatePublisher
{
    Task PublishAsync(EventEnvelope<InstrumentCandidate> candidate, CancellationToken cancellationToken);
}
