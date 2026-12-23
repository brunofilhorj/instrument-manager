namespace InstrumentManager.Contracts;

/// <summary>
/// Summary of one raw batch after normalization: how many candidates and enrichment items left and which items did not,
/// grouped by reason and kind. One event per batch, so a file with thousands of out-of-scope funds
/// does not flood the topic (design, decision 26).
/// </summary>
public sealed record IngestBatchNormalized(
    string SourceId,
    string BatchId,
    string Format,
    int Candidates,
    int? ProfileVersion,
    IReadOnlyList<SkippedItems> Skipped,
    int EnrichmentItems = 0);

/// <summary>
/// Items of a batch that did not become a candidate for the same reason and kind.
/// <see cref="Examples"/> holds up to <see cref="IngestSkipReasons.MaxExamples"/> entries: the item subject
/// (preferred identifier) when the item was mapped, followed by the error when its data was rejected,
/// or the mapper's reason when it was not mapped.
/// </summary>
public sealed record SkippedItems(
    string Reason,
    string? Kind,
    int Count,
    IReadOnlyList<string> Examples);
