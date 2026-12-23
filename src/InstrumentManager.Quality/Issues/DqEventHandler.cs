using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using InstrumentManager.Quality.Persistence;
using InstrumentManager.Quality.Shadow;

namespace InstrumentManager.Quality.Issues;

/// <summary>
/// Consome <c>im.dq.v1</c>. Conflito abre ou atualiza a issue, e conflito que deixou de existir a encerra; divergência Shadow vai para o relatório
/// e não abre issue. Entrega ao menos uma vez: o <c>EventId</c> já visto não muda nada.
/// </summary>
public sealed class DqEventHandler(IssueStore issues, ShadowReportStore shadow, ConsumedEventStore consumed)
    : IEventHandler<object>
{
    public Task HandleAsync(EventEnvelope<object> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.Data switch
        {
            DqConflictDetected conflict => issues.RecordConflictAsync(envelope, conflict, cancellationToken),
            DqConflictCleared cleared => issues.ClearConflictAsync(envelope, cleared, cancellationToken),
            DqShadowDivergenceDetected divergence => shadow.RecordAsync(envelope, divergence, cancellationToken),
            DqResolved => consumed.AcknowledgeAsync(envelope.EventId, envelope.Type, cancellationToken),
            _ => throw new InvalidOperationException($"Evento '{envelope.Type}' não é consumido pelo Quality."),
        };
    }
}
