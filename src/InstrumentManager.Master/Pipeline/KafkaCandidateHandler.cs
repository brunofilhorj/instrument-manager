using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Aplica o <c>instrument.candidate</c> que chega pelo Kafka. A entrega é ao menos uma vez: um <c>EventId</c> já aplicado
/// é ignorado. O registro do aplicado vem depois da aplicação; se o processo cair no meio, a reentrega reaplica,
/// e o <see cref="CandidateApplier"/> não grava claim, versão nem evento para a mesma observação.
/// Exceção sobe para o consumidor, que tenta de novo e, esgotado, desvia para a DLQ.
/// </summary>
public sealed class KafkaCandidateHandler(CandidateApplier applier, CandidateInbox inbox) : IEventHandler<InstrumentCandidate>
{
    public async Task HandleAsync(EventEnvelope<InstrumentCandidate> candidate, CancellationToken cancellationToken)
    {
        if (await inbox.IsProcessedAsync(candidate.EventId, cancellationToken))
            return;

        await applier.ApplyAsync(candidate, cancellationToken);
        await inbox.RecordProcessedAsync(candidate, cancellationToken);
    }
}
