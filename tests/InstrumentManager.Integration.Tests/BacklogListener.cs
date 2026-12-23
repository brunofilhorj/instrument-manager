using System.Diagnostics.Metrics;
using InstrumentManager.Telemetry;

namespace InstrumentManager.Integration.Tests;

/// <summary>Reads the gauges of one host as OpenTelemetry does on collection, by source and type.</summary>
internal sealed class BacklogListener : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly Dictionary<(string Source, string Type), long> _pending = [];
    private readonly Dictionary<(string Source, string Type), double> _age = [];

    public BacklogListener(BacklogMetrics metrics)
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (ReferenceEquals(instrument.Meter.Scope, metrics))
                listener.EnableMeasurementEvents(instrument);
        };
        _listener.SetMeasurementEventCallback<long>((_, value, tags, _) => _pending[KeyOf(tags)] = value);
        _listener.SetMeasurementEventCallback<double>((_, value, tags, _) => _age[KeyOf(tags)] = value);
        _listener.Start();
    }

    public (long Pending, TimeSpan OldestAge) Read(string source, string type)
    {
        _listener.RecordObservableInstruments();
        return (_pending[(source, type)], TimeSpan.FromSeconds(_age[(source, type)]));
    }

    public void Dispose() => _listener.Dispose();

    private static (string, string) KeyOf(ReadOnlySpan<KeyValuePair<string, object?>> tags) =>
        ((string)tags[0].Value!, (string)tags[1].Value!);
}
