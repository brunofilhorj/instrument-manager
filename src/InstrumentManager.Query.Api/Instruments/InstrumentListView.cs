namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Uma página da listagem. <paramref name="NextCursor"/> é nulo na última.
/// </summary>
public sealed record InstrumentListView(IReadOnlyList<InstrumentSummaryView> Items, string? NextCursor);
