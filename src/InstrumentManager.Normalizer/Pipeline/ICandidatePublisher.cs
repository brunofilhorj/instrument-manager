using InstrumentManager.Contracts;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Publica <c>instrument.candidate</c>. O transporte padrão é a <c>candidate_inbox</c> no PostgreSQL; o Kafka é a alternativa
/// da Fase 1, e o canal em memória fica para os testes que leem o candidate no mesmo processo.
/// </summary>
public interface ICandidatePublisher
{
    Task PublishAsync(EventEnvelope<InstrumentCandidate> candidate, CancellationToken cancellationToken);
}
