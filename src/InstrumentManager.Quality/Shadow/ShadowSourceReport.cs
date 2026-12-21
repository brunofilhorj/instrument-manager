using System.Text.Json;

namespace InstrumentManager.Quality.Shadow;

/// <summary>
/// Relatório Shadow de uma fonte, montado só com <c>dq.shadow-divergence-detected</c>.
/// <see cref="CoveredPaths"/> são os caminhos citados nesses eventos: a fonte cobriu o caminho e o valor divergiu.
/// Caminho que a fonte não trouxe não vem nesse evento e continua na métrica de cobertura do Master.
/// </summary>
public sealed record ShadowSourceReport(
    string SourceId,
    int DivergenceCount,
    IReadOnlyList<string> CoveredPaths,
    IReadOnlyList<ShadowPathReport> DivergencesByPath);

public sealed record ShadowPathReport(
    string Path,
    int DivergenceCount,
    IReadOnlyList<ShadowDivergenceReport> Divergences);

public sealed record ShadowDivergenceReport(
    string InstrumentId,
    JsonElement ActiveValue,
    JsonElement ShadowValue,
    string Outcome,
    DateTimeOffset DetectedAt);
