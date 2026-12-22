using InstrumentManager.Contracts;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Collects what happened to each item of a batch and builds the <see cref="IngestBatchNormalized"/> summary.
/// Skipped items are grouped by reason and kind, keeping the first examples of each group.
/// </summary>
internal sealed class BatchSummary
{
    private readonly Dictionary<(string Reason, string? Kind), Group> _groups = [];
    private int _candidates;
    private int _enrichmentItems;

    public void Published() => _candidates++;

    public void EnrichmentPublished() => _enrichmentItems++;

    public void Skipped(string reason, string? kind, string example)
    {
        if (!_groups.TryGetValue((reason, kind), out var group))
        {
            group = new Group();
            _groups[(reason, kind)] = group;
        }

        group.Count++;
        if (group.Examples.Count < IngestSkipReasons.MaxExamples)
            group.Examples.Add(example.Replace("\0", "", StringComparison.Ordinal)); // jsonb rejects NUL.
    }

    public IngestBatchNormalized Build(StoredBatch batch, int? profileVersion) =>
        new(
            batch.SourceId,
            batch.BatchId,
            batch.Format,
            _candidates,
            profileVersion,
            _groups
                .Select(entry => new SkippedItems(entry.Key.Reason, entry.Key.Kind, entry.Value.Count, entry.Value.Examples.ToArray()))
                .ToArray(),
            _enrichmentItems);

    private sealed class Group
    {
        public int Count { get; set; }

        public List<string> Examples { get; } = [];
    }
}
