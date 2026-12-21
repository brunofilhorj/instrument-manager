using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Etapa de SLA de uma issue aberta: idade + <see cref="CurationSla"/> → aviso, responsável ou alerta.
/// Sem regra para a criticidade e a classe, a issue não escala.
/// </summary>
public static class SlaEvaluator
{
    /// <summary>Etapa mais alta já vencida em <paramref name="asOf"/>, ou <c>null</c> se nenhuma venceu.</summary>
    public static EscalationStage? StageReached(
        DateTimeOffset openedAt,
        DateTimeOffset asOf,
        CurationSla sla,
        Criticality? criticality,
        InstrumentKind? kind)
    {
        ArgumentNullException.ThrowIfNull(sla);
        EscalationStage? reached = null;
        foreach (var step in NewlyReached(openedAt, asOf, sla, criticality, kind, alreadyReached: null))
            reached = step.Stage;

        return reached;
    }

    /// <summary>
    /// Etapas cujo prazo já venceu e que ainda não tinham sido registradas, na ordem do SLA.
    /// Um job atrasado dispara cada etapa pulada, para cada uma gerar a notificação.
    /// </summary>
    public static IReadOnlyList<EscalationStep> NewlyReached(
        DateTimeOffset openedAt,
        DateTimeOffset asOf,
        CurationSla sla,
        Criticality? criticality,
        InstrumentKind? kind,
        EscalationStage? alreadyReached)
    {
        ArgumentNullException.ThrowIfNull(sla);
        if (criticality is null || kind is null)
            return [];

        var due = new List<EscalationStep>();
        foreach (var step in sla.StepsFor(criticality.Value, kind.Value))
        {
            if (alreadyReached is { } current && step.Stage <= current)
                continue;
            if (asOf < BusinessCalendar.Deadline(openedAt, step.After))
                break;

            due.Add(step);
        }

        return due;
    }
}
