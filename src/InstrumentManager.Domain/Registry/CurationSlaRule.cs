using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Prazos de curadoria para uma criticidade, em todas as classes (lista vazia) ou nas classes citadas.
/// As etapas seguem a ordem aviso, responsável e alerta, com prazos crescentes.
/// </summary>
public sealed record CurationSlaRule
{
    public CurationSlaRule(Criticality criticality, IReadOnlyList<InstrumentKind> kinds, IReadOnlyList<EscalationStep> steps)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(steps);
        EnsureOrdered(steps);

        Criticality = criticality;
        Kinds = kinds;
        Steps = steps;
    }

    public Criticality Criticality { get; }

    public IReadOnlyList<InstrumentKind> Kinds { get; }

    public IReadOnlyList<EscalationStep> Steps { get; }

    public bool CoversAllKinds => Kinds.Count == 0;

    public bool Covers(Criticality criticality, InstrumentKind? kind) =>
        Criticality == criticality && (CoversAllKinds || (kind is { } known && Kinds.Contains(known)));

    private static void EnsureOrdered(IReadOnlyList<EscalationStep> steps)
    {
        for (var index = 1; index < steps.Count; index++)
        {
            var previous = steps[index - 1];
            var current = steps[index];
            if (current.Stage <= previous.Stage || current.After <= previous.After)
                throw new ArgumentException(
                    "Etapas fora de ordem: cada etapa vem depois da anterior e com prazo maior.", nameof(steps));
        }
    }
}
