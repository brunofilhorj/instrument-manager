using System.Diagnostics.Metrics;

namespace InstrumentManager.Telemetry;

/// <param name="ItemType">Enrichment type, or <c>candidate</c> for an item of the registry.</param>
public sealed record Backlog(string SourceId, string ItemType, long Count, TimeSpan OldestAge);

/// <summary>
/// How many items wait and for how long, by source and type: <c>{name}.pending</c> and <c>{name}.oldest_age</c>.
/// The host records what it measured, and OpenTelemetry reads it on collection.
/// </summary>
public abstract class BacklogMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly Lock _gate = new();
    private readonly Dictionary<(string SourceId, string ItemType), Backlog> _current = [];

    protected BacklogMetrics(string meterName, string name, string description)
    {
        // The scope tells apart the meters of two hosts in the same process, as in tests.
        _meter = new Meter(new MeterOptions(meterName) { Scope = this });
        _meter.CreateObservableGauge($"{name}.pending", () => Observe(backlog => backlog.Count), "{item}", description);
        _meter.CreateObservableGauge(
            $"{name}.oldest_age", () => Observe(backlog => backlog.OldestAge.TotalSeconds), "s", $"{description} Age of the oldest.");
    }

    public void Record(IReadOnlyCollection<Backlog> measured)
    {
        ArgumentNullException.ThrowIfNull(measured);
        lock (_gate)
        {
            // A queue that emptied goes to zero. If it just vanished, the last value would hold the alert for minutes.
            foreach (var key in _current.Keys.ToArray())
                _current[key] = _current[key] with { Count = 0, OldestAge = TimeSpan.Zero };
            foreach (var backlog in measured)
                _current[(backlog.SourceId, backlog.ItemType)] = backlog;
        }
    }

    public void Dispose()
    {
        _meter.Dispose();
        GC.SuppressFinalize(this);
    }

    private Measurement<T>[] Observe<T>(Func<Backlog, T> value)
        where T : struct
    {
        lock (_gate)
        {
            return _current.Values
                .Select(backlog => new Measurement<T>(
                    value(backlog),
                    new KeyValuePair<string, object?>("source.id", backlog.SourceId),
                    new KeyValuePair<string, object?>("enrichment.type", backlog.ItemType)))
                .ToArray();
        }
    }
}
