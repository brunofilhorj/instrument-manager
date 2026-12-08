using System.Text.Json.Serialization;

namespace InstrumentManager.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<FundCategory>))]
public enum FundCategory
{
    RF,
    Multimercado,
    Acoes,
    FII,
    ETF,
    FIDC,
}

public sealed record FundFees(decimal? AdminFee, decimal? PerformanceFee);

public sealed record FundExtension(
    int SchemaVersion,
    string? Cnpj,
    FundCategory? Category,
    string? CvmClass,
    string? CvmSubclass,
    string? Manager,
    string? Administrator,
    string? Custodian,
    int? QuotaConversion,
    int? Settlement,
    decimal? MinInitial,
    FundFees? Fees,
    string? Benchmark) : InstrumentExtension(SchemaVersion)
{
    public string? Cnpj
    {
        get;
        init => field = Guard.CnpjOrNull(value, nameof(Cnpj));
    } = Guard.CnpjOrNull(Cnpj, nameof(Cnpj));

    public int? QuotaConversion
    {
        get;
        init => field = Guard.NonNegativeOrNull(value, nameof(QuotaConversion));
    } = Guard.NonNegativeOrNull(QuotaConversion, nameof(QuotaConversion));

    public int? Settlement
    {
        get;
        init => field = Guard.NonNegativeOrNull(value, nameof(Settlement));
    } = Guard.NonNegativeOrNull(Settlement, nameof(Settlement));

    public decimal? MinInitial
    {
        get;
        init => field = value is null or >= 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(MinInitial), value, "Aplicação mínima negativa.");
    } = MinInitial is null or >= 0
        ? MinInitial
        : throw new ArgumentOutOfRangeException(nameof(MinInitial), MinInitial, "Aplicação mínima negativa.");

    public override bool BelongsTo(InstrumentKind kind) =>
        kind is InstrumentKind.Fund or InstrumentKind.FII or InstrumentKind.ETF;
}
