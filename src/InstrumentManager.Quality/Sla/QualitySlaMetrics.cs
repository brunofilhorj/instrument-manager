using System.Diagnostics.Metrics;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Quality.Sla;

/// <summary>
/// Instantâneo para o Grafana (T-30): issues abertas por etapa de SLA e fontes atrasadas.
/// </summary>
public sealed class QualitySlaMetrics
{
    public const string MeterName = "InstrumentManager.Quality";

    private readonly object _gate = new();
    private IReadOnlyDictionary<string, long> _issuesByStage = new Dictionary<string, long>(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, long> _delayedSources = new Dictionary<string, long>(StringComparer.Ordinal);

    public QualitySlaMetrics()
    {
        var meter = new Meter(MeterName);
        meter.CreateObservableGauge(
            "quality.issues.sla",
            ObserveIssues,
            unit: "{issue}",
            description: "Open curation issues by SLA stage.");
        meter.CreateObservableGauge(
            "quality.sources.delayed",
            ObserveDelayedSources,
            unit: "{source}",
            description: "Sources whose last Landing batch is past the freshness SLA.");
    }

    public void Record(
        IReadOnlyDictionary<string, long> issuesByStage,
        IReadOnlyDictionary<string, long> delayedSources)
    {
        ArgumentNullException.ThrowIfNull(issuesByStage);
        ArgumentNullException.ThrowIfNull(delayedSources);
        lock (_gate)
        {
            _issuesByStage = issuesByStage;
            _delayedSources = delayedSources;
        }
    }

    private IEnumerable<Measurement<long>> ObserveIssues()
    {
        lock (_gate)
        {
            foreach (var stage in new[] { "None", nameof(EscalationStage.Warning), nameof(EscalationStage.Owner), nameof(EscalationStage.Alert) })
            {
                _issuesByStage.TryGetValue(stage, out var count);
                yield return new Measurement<long>(count, new KeyValuePair<string, object?>("sla.stage", stage));
            }
        }
    }

    private IEnumerable<Measurement<long>> ObserveDelayedSources()
    {
        lock (_gate)
        {
            if (_delayedSources.Count == 0)
            {
                yield return new Measurement<long>(0);
                yield break;
            }

            foreach (var (sourceId, delayed) in _delayedSources)
                yield return new Measurement<long>(delayed, new KeyValuePair<string, object?>("source.id", sourceId));
        }
    }
}
