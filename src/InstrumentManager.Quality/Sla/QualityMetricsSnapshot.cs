namespace InstrumentManager.Quality.Sla;

/// <summary>
/// O que o job de SLA mediu numa volta, para o <see cref="QualitySlaMetrics"/> expor até a próxima.
/// </summary>
/// <param name="IssuesByStage">Issues abertas por etapa de SLA (<c>None</c> antes da primeira).</param>
/// <param name="DelayedSources">1 para fonte que passou do SLA de frescor, 0 para a que está em dia.</param>
/// <param name="SourceLag">Idade do último lote de cada fonte. Fonte sem lote fica de fora.</param>
/// <param name="OpenConflictsByCriticality">Conflitos abertos (campo e identidade) por criticidade (<c>None</c> sem criticidade).</param>
public sealed record QualityMetricsSnapshot(
    IReadOnlyDictionary<string, long> IssuesByStage,
    IReadOnlyDictionary<string, long> DelayedSources,
    IReadOnlyDictionary<string, TimeSpan> SourceLag,
    IReadOnlyDictionary<string, long> OpenConflictsByCriticality)
{
    public static QualityMetricsSnapshot Empty { get; } = new(
        new Dictionary<string, long>(StringComparer.Ordinal),
        new Dictionary<string, long>(StringComparer.Ordinal),
        new Dictionary<string, TimeSpan>(StringComparer.Ordinal),
        new Dictionary<string, long>(StringComparer.Ordinal));
}
