using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// SLA de curadoria por criticidade e classe. Sem regra que cubra a issue, ela não escala.
/// </summary>
public sealed record CurationSla
{
    public CurationSla(IReadOnlyList<CurationSlaRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Rules = rules;
    }

    public IReadOnlyList<CurationSlaRule> Rules { get; }

    /// <summary>Etapas da regra mais específica (a que cita a classe vence a que vale para todas). Sem classe, só valem as que cobrem todas.</summary>
    public IReadOnlyList<EscalationStep> StepsFor(Criticality criticality, InstrumentKind? kind) =>
        Rules
            .Where(rule => rule.Covers(criticality, kind))
            .OrderBy(rule => rule.CoversAllKinds)
            .Select(rule => rule.Steps)
            .FirstOrDefault() ?? [];
}
