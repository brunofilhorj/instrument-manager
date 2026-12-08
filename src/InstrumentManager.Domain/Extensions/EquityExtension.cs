using System.Text.Json.Serialization;

namespace InstrumentManager.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<ShareClass>))]
public enum ShareClass
{
    ON,
    PN,
    UNIT,
    BDR,
}

public sealed record EquityExtension(
    int SchemaVersion,
    ShareClass? ShareClass,
    int? LotSize,
    decimal? TickSize,
    string? Market,
    string? Sector) : InstrumentExtension(SchemaVersion)
{
    public int? LotSize
    {
        get;
        init => field = Guard.PositiveOrNull(value, nameof(LotSize));
    } = Guard.PositiveOrNull(LotSize, nameof(LotSize));

    public decimal? TickSize
    {
        get;
        init => field = Guard.PositiveOrNull(value, nameof(TickSize));
    } = Guard.PositiveOrNull(TickSize, nameof(TickSize));

    public override bool BelongsTo(InstrumentKind kind) =>
        kind is InstrumentKind.Equity or InstrumentKind.Unit or InstrumentKind.BDR;
}
