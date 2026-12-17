using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Compara duas versões da política de campo e diz o que recalcular (decisão 14 do design da Fase 1).
/// Função pura: o Master usa o resultado para escolher os instrumentos, e a survivorship decide se o valor muda.
/// </summary>
public static class FieldPolicyDiff
{
    /// <summary>
    /// Alvos por classe da política nova. Classe nova ou padrão do documento alterado (ordem de fontes ou
    /// <c>defaults</c>) recalcula todos os caminhos; senão, só os caminhos cuja política ou grupo mudou.
    /// Classe que saiu da política não é recalculada: a política nova não sabe resolvê-la.
    /// </summary>
    public static IReadOnlyList<PolicyRecalculationTarget> Between(FieldPolicySet previous, FieldPolicySet next)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        return Enum.GetValues<InstrumentKind>()
            .Where(next.Covers)
            .Select(kind => TargetFor(kind, previous, next))
            .OfType<PolicyRecalculationTarget>()
            .ToArray();
    }

    private static PolicyRecalculationTarget? TargetFor(InstrumentKind kind, FieldPolicySet previous, FieldPolicySet next)
    {
        if (!previous.Covers(kind) || DefaultsDiffer(previous.Document, next.Document))
            return PolicyRecalculationTarget.AllPathsOf(kind);

        var paths = previous.ConfiguredPaths(kind)
            .Union(next.ConfiguredPaths(kind), StringComparer.Ordinal)
            .Where(path => PathChanged(kind, path, previous, next))
            .SelectMany(path => next.GroupOf(kind, path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return paths.Length == 0 ? null : new PolicyRecalculationTarget(kind, AllPaths: false, paths);
    }

    private static bool DefaultsDiffer(FieldPolicyDocument previous, FieldPolicyDocument next) =>
        previous.Defaults != next.Defaults
        || !previous.SourceOrder.SequenceEqual(next.SourceOrder, StringComparer.Ordinal);

    private static bool PathChanged(InstrumentKind kind, string path, FieldPolicySet previous, FieldPolicySet next) =>
        !SamePolicy(previous.PolicyFor(kind, path), next.PolicyFor(kind, path))
        || !previous.GroupOf(kind, path).SequenceEqual(next.GroupOf(kind, path), StringComparer.Ordinal);

    // O record compara a lista por referência; a ordem de fontes precisa ser comparada item a item.
    private static bool SamePolicy(FieldPolicy previous, FieldPolicy next) =>
        previous with { SourceOrder = [] } == next with { SourceOrder = [] }
        && previous.SourceOrder.SequenceEqual(next.SourceOrder, StringComparer.Ordinal);
}
