namespace InstrumentManager.Domain;

/// <summary>
/// One listing of an instrument under a B3 security id. The exchange may replace the id while the ticker and the ISIN
/// stay the same, and a source may keep sending the old listings as active. The greatest line is the current one:
/// first the ones already trading, then the last reported, then the last to start.
/// </summary>
/// <param name="ReportedOn">Last day the exchange listed it, as told by the source.</param>
/// <param name="TradingStart">First trading day. A line may be reported before it.</param>
public sealed record TradingLine(string Id, DateOnly? ReportedOn, DateOnly? TradingStart)
{
    public string Id { get; } = Guard.NotBlank(Id, nameof(Id));

    public DateOnly? ReportedOn { get; } = Guard.KnownDate(ReportedOn, nameof(ReportedOn));

    public DateOnly? TradingStart { get; } = Guard.KnownDate(TradingStart, nameof(TradingStart));

    /// <summary>Compares with the report date and not with the clock, so a replay gives the same answer.</summary>
    public bool HasStarted => TradingStart is null || ReportedOn >= TradingStart;

    /// <summary>Orders from the oldest to the current line. The id only breaks ties, to never depend on arrival order.</summary>
    public static IComparer<TradingLine?> Recency { get; } = Comparer<TradingLine?>.Create(CompareRecency);

    /// <summary>Whether this line may speak for the instrument, given the one that does today.</summary>
    public bool CanReplace(TradingLine current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return Id == current.Id || IsNewerThan(current);
    }

    public bool IsNewerThan(TradingLine other) => Recency.Compare(this, other) > 0;

    private static int CompareRecency(TradingLine? left, TradingLine? right)
    {
        if (left is null || right is null)
            return (left is null ? 0 : 1) - (right is null ? 0 : 1);

        var order = left.HasStarted.CompareTo(right.HasStarted);
        if (order == 0)
            order = Nullable.Compare(left.ReportedOn, right.ReportedOn);
        if (order == 0)
            order = Nullable.Compare(left.TradingStart, right.TradingStart);
        return order != 0 ? order : string.CompareOrdinal(left.Id, right.Id);
    }
}
