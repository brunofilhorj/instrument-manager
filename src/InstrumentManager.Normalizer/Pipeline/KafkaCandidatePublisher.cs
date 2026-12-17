using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Publica <c>instrument.candidate</c> no <c>im.instrument.candidate.v1</c>. A chave é o identificador preferencial
/// (o <see cref="EventEnvelope{T}.Subject"/>), o que mantém em ordem os candidates de um mesmo instrumento.
/// O <c>EventId</c> determinístico da Fase 0 segue como chave de idempotência no Master.
/// </summary>
public sealed class KafkaCandidatePublisher(IEventProducer<InstrumentCandidate> producer) : ICandidatePublisher
{
    public Task PublishAsync(EventEnvelope<InstrumentCandidate> candidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return producer.ProduceAsync(Topics.InstrumentCandidate, candidate.Subject, candidate, cancellationToken);
    }
}
