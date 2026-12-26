using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Messaging;
using InstrumentManager.Quality.Outbox;

namespace InstrumentManager.Quality.Issues;

/// <summary>
/// O <c>dq.resolved</c> de uma decisão. O id deriva da issue, então a mesma decisão não sai duas vezes.
/// </summary>
internal static class ResolvedEvent
{
    // Namespace fixo do EventId. Trocar o valor muda todos os ids e quebra a deduplicação.
    private static readonly Guid Namespace = new("c4a1e6b2-7d38-4f0a-9c55-2e8b1a6d4f70");

    public static OutboxMessage Create(Issue issue, CurationOutcome outcome, string actor, DateTimeOffset occurredAt)
    {
        var resolved = new DqResolved(
            issue.InstrumentId,
            issue.Path,
            outcome.Decision,
            outcome.WinningClaimId,
            actor,
            issue.Category,
            issue.IssueId.ToString(),
            outcome.Value,
            outcome.ValidTo,
            outcome.TargetInstrumentId,
            issue.EnrichmentItemId,
            outcome.Reason,
            issue.QuarantineId);

        return new OutboxMessage(
            NameBasedEventId.Create(Namespace, $"{issue.IssueId}:{outcome.Status}"),
            EventTypes.DqResolved,
            SchemaFiles.LatestOf(EventTypes.DqResolved).Version,
            issue.InstrumentId,
            occurredAt,
            issue.CorrelationId,
            issue.CauseEventId,
            Topics.Dq,
            JsonSerializer.SerializeToElement(resolved));
    }
}
