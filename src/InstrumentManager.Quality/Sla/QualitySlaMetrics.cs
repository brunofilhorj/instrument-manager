using System.Diagnostics.Metrics;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Quality.Sla;

/// <summary>
/// Instantâneo para o Grafana (decisão 23): issues abertas por etapa de SLA, fontes atrasadas, idade do último lote
/// por fonte e conflitos abertos por criticidade. O job de SLA grava a cada volta; o OpenTelemetry lê na coleta.
/// </summary>
public sealed class QualitySlaMetrics
{
    public const string MeterName = "InstrumentManager.Quality";

    private static readonly string[] Stages =
        ["None", nameof(EscalationStage.Warning), nameof(EscalationStage.Owner), nameof(EscalationStage.Alert)];

    private static readonly string[] Criticalities =
        [nameof(Criticality.Critical), nameof(Criticality.Normal), nameof(Criticality.Low), "None"];

    private readonly object _gate = new();
    private QualityMetricsSnapshot _snapshot = QualityMetricsSnapshot.Empty;

    public QualitySlaMetrics()
    {
        var meter = new Meter(MeterName);
        meter.CreateObservableGauge(
            "quality.issues.sla",
            () => ObserveZeroFilled(snapshot => snapshot.IssuesByStage, Stages, "sla.stage"),
            unit: "{issue}",
            description: "Open curation issues by SLA stage.");
        meter.CreateObservableGauge(
            "quality.sources.delayed",
            ObserveDelayedSources,
            unit: "{source}",
            description: "Sources whose last Landing batch is past the freshness SLA.");
        meter.CreateObservableGauge(
            "quality.sources.lag",
            ObserveSourceLag,
            unit: "s",
            description: "Age of the last Landing batch of each source.");
        meter.CreateObservableGauge(
            "quality.conflicts.open",
            () => ObserveZeroFilled(snapshot => snapshot.OpenConflictsByCriticality, Criticalities, "criticality"),
            unit: "{issue}",
            description: "Open field and identity conflicts by criticality.");
    }

    public void Record(QualityMetricsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate)
            _snapshot = snapshot;
    }

    private QualityMetricsSnapshot Current()
    {
        lock (_gate)
            return _snapshot;
    }

    private IEnumerable<Measurement<long>> ObserveZeroFilled(
        Func<QualityMetricsSnapshot, IReadOnlyDictionary<string, long>> select,
        IEnumerable<string> keys,
        string tag)
    {
        var counts = select(Current());
        return keys.Select(key => new Measurement<long>(
            counts.GetValueOrDefault(key),
            new KeyValuePair<string, object?>(tag, key)));
    }

    private IEnumerable<Measurement<long>> ObserveDelayedSources()
    {
        var delayed = Current().DelayedSources;
        if (delayed.Count == 0)
            return [new Measurement<long>(0)];

        return delayed.Select(source => new Measurement<long>(
            source.Value,
            new KeyValuePair<string, object?>("source.id", source.Key)));
    }

    private IEnumerable<Measurement<double>> ObserveSourceLag() =>
        Current().SourceLag.Select(source => new Measurement<double>(
            source.Value.TotalSeconds,
            new KeyValuePair<string, object?>("source.id", source.Key)));
}
