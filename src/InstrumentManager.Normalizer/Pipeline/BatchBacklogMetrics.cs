using System.Diagnostics.Metrics;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Batches being retried and batches in quarantine. The pump records the counts after each drain and
/// OpenTelemetry reads them on collection.
/// </summary>
public sealed class BatchBacklogMetrics : IDisposable
{
    public const string MeterName = "InstrumentManager.Normalizer";

    private readonly Meter _meter;
    private BatchBacklog _backlog = new(0, 0);

    public BatchBacklogMetrics()
    {
        // The scope tells apart the meters of two hosts in the same process, as in tests.
        _meter = new Meter(new MeterOptions(MeterName) { Scope = this });
        _meter.CreateObservableGauge(
            "normalizer.batches.retrying",
            () => Volatile.Read(ref _backlog).Retrying,
            unit: "{batch}",
            description: "Raw batches waiting for a new attempt after a failure.");
        _meter.CreateObservableGauge(
            "normalizer.batches.quarantined",
            () => Volatile.Read(ref _backlog).Quarantined,
            unit: "{batch}",
            description: "Raw batches that exhausted their attempts and wait for a manual retry.");
    }

    public void Record(BatchBacklog backlog)
    {
        ArgumentNullException.ThrowIfNull(backlog);
        Volatile.Write(ref _backlog, backlog);
    }

    public void Dispose() => _meter.Dispose();
}
