using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace InstrumentManager.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<FixedIncomeType>))]
public enum FixedIncomeType
{
    CDB,
    LCI,
    LCA,
    Debenture,
    CRI,
    CRA,
    LCD,
    LF,
    LFT,

    [JsonStringEnumMemberName("NTN-B")]
    NTNB,
}

[JsonConverter(typeof(JsonStringEnumConverter<RateIndexer>))]
public enum RateIndexer
{
    PRE,
    CDI,
    IPCA,
    SELIC,
}

[JsonConverter(typeof(JsonStringEnumConverter<Compounding>))]
public enum Compounding
{
    Compound,
    Simple,
}

[JsonConverter(typeof(JsonStringEnumConverter<DayCount>))]
public enum DayCount
{
    BusinessDays,
    CalendarDays,
}

public sealed record AccrualConvention(Compounding Compounding, DayCount DayCount, int DayCountBase)
{
    public const int BusinessDayBase = 252;
    public const int Actual360Base = 360;

    public int DayCountBase
    {
        get;
        init => field = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(DayCountBase), value, "Base de contagem de dias deve ser positiva.");
    } = DayCountBase > 0
        ? DayCountBase
        : throw new ArgumentOutOfRangeException(nameof(DayCountBase), DayCountBase, "Base de contagem de dias deve ser positiva.");
}

public sealed record TaxExemptions(bool PfIncome, bool PjIncome, bool PfIof, bool PjIof);

public sealed record ScheduleEntry(DateOnly Date, decimal Amount)
{
    public DateOnly Date
    {
        get;
        init => field = Guard.KnownDate(value, nameof(Date))!.Value;
    } = Guard.KnownDate(Date, nameof(Date))!.Value;
}

public sealed record FixedIncomeExtension(
    int SchemaVersion,
    FixedIncomeType? Type,
    bool? IsBankIssued,
    RateIndexer? Indexer,
    decimal? IndexPercent,
    decimal? FixedRate,
    AccrualConvention? Accrual,
    DateOnly? IssueDate,
    DateOnly? Maturity,
    decimal? NominalValue,
    bool? IsTradable,
    string? EarlyTermination,
    ImmutableArray<ScheduleEntry>? Coupons,
    ImmutableArray<ScheduleEntry>? Amortization,
    bool? Callable,
    string? Rating,
    int? LiquidityDays,
    TaxExemptions? TaxExemptions) : InstrumentExtension(SchemaVersion)
{
    public DateOnly? IssueDate
    {
        get;
        init => field = Guard.KnownDate(value, nameof(IssueDate));
    } = Guard.KnownDate(IssueDate, nameof(IssueDate));

    public DateOnly? Maturity
    {
        get;
        init => field = Guard.KnownDate(value, nameof(Maturity));
    } = Guard.KnownDate(Maturity, nameof(Maturity));

    public decimal? NominalValue
    {
        get;
        init => field = Guard.PositiveOrNull(value, nameof(NominalValue));
    } = Guard.PositiveOrNull(NominalValue, nameof(NominalValue));

    public int? LiquidityDays
    {
        get;
        init => field = Guard.NonNegativeOrNull(value, nameof(LiquidityDays));
    } = Guard.NonNegativeOrNull(LiquidityDays, nameof(LiquidityDays));

    public override bool BelongsTo(InstrumentKind kind) => kind.IsFixedIncome();
}
