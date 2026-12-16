using InstrumentManager.Contracts;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Publica <c>instrument.candidate</c>. O transporte padrão é a <c>candidate_inbox</c> no PostgreSQL;
/// o canal em memória fica para os testes que leem o candidate no mesmo processo.
/// </summary>
public interface ICandidatePublisher
{
    Task PublishAsync(EventEnvelope<InstrumentCandidate> candidate, CancellationToken cancellationToken);
}
