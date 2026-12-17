using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Recálculo pedido por uma versão da política de campo: a política a aplicar, as classes e caminhos que ela
/// mudou em relação à última aplicada por inteiro, e até onde já foi (os instrumentos seguem a ordem do id).
/// </summary>
public sealed record FieldPolicyRecalculation(
    int Version,
    FieldPolicySet Policy,
    IReadOnlyList<PolicyRecalculationTarget> Targets,
    Guid? LastInstrumentId)
{
    public OutboxCause Cause => OutboxCause.ForFieldPolicy(Version);

    public PolicyRecalculationTarget? TargetFor(InstrumentKind kind) =>
        Targets.FirstOrDefault(target => target.Kind == kind);
}
