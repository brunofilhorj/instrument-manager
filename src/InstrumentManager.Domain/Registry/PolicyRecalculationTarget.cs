namespace InstrumentManager.Domain.Registry;

/// <summary>
/// O que uma mudança de política obriga a recalcular numa classe: todos os caminhos (mudou o padrão que
/// vale para qualquer caminho) ou só os listados, já com os grupos inteiros.
/// </summary>
public sealed record PolicyRecalculationTarget(InstrumentKind Kind, bool AllPaths, IReadOnlyList<string> Paths)
{
    public static PolicyRecalculationTarget AllPathsOf(InstrumentKind kind) => new(kind, AllPaths: true, Paths: []);
}
