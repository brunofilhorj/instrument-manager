using System.Diagnostics.Metrics;

namespace InstrumentManager.Master.Pipeline;

internal static class MasterShadowMetrics
{
    private static readonly Meter Meter = new("InstrumentManager.Master");
    private static readonly Counter<long> Divergences = Meter.CreateCounter<long>("master.shadow.divergences");
    private static readonly Counter<long> Coverage = Meter.CreateCounter<long>("master.shadow.coverage");

    public static void RecordDivergences(string sourceId, long count) =>
        Divergences.Add(count, new KeyValuePair<string, object?>("source.id", sourceId));

    public static void RecordCoverage(string sourceId, string path, bool isCovered) =>
        Coverage.Add(
            1,
            new KeyValuePair<string, object?>("source.id", sourceId),
            new KeyValuePair<string, object?>("field.path", path),
            new KeyValuePair<string, object?>("covered", isCovered));
}
