using System.Globalization;
using System.Text.Json;

namespace InstrumentManager.Sources.Inoa;

internal sealed record InoaFields(
    string? CfiCode,
    string? AssetCode,
    string? Category,
    string? Symbol,
    string? Isin,
    string? SecurityId,
    string? SecurityIdIssuer,
    string? CetipCode,
    string? SelicCode,
    string? VendorId,
    string? Description,
    string? Specification,
    string? SectorCode,
    string? Governance,
    string? Exchange,
    string? Currency,
    string? Status,
    string? Segment,
    string? MarketClassification,
    int? LotSize,
    decimal? PxDivisor,
    DateOnly? IssueDate,
    DateOnly? MaturityDate,
    DateOnly? ReportDate,
    DateOnly? TradingStart,
    NormalizedIssuer? Issuer,
    string? DebtType,
    string? DebtCategory,
    string? Indexer,
    decimal? IndexPercent,
    decimal? FixedRate,
    string? AccrualType,
    string? AccrualDayCount,
    decimal? NominalValue,
    bool? IsTradable,
    string? EarlyTermination,
    bool? IsBankIssued,
    bool? IsConfirmed,
    bool? NaturalPersonIncomeTaxExempt,
    bool? LegalEntityIncomeTaxExempt,
    bool? NaturalPersonIofExempt,
    bool? LegalEntityIofExempt)
{
    private const string SelicExchange = "SELC";

    public static InoaFields Read(JsonElement item) => new(
        String(item, "cfiCode"),
        String(item, "consolidatedAssetCode"),
        String(item, "instrumentCategory"),
        Code(item, "symbol"),
        PayloadValues.Isin(String(item, "isin")),
        Code(item, "securityID"),
        Code(item, "securityIdIssuerCode"),
        Code(item, "cetipCode") ?? CetipCodeInClearing(item),
        Code(item, "selicCode"),
        String(item, "id"),
        String(item, "description"),
        String(item, "specification"),
        String(item, "sectorCode"),
        String(item, "governanceIndicator"),
        Code(item, "exchange"),
        Code(item, "unitOrCurrency"),
        String(item, "activationStatus"),
        String(item, "segment"),
        String(item, "marketClassification"),
        Lot(item),
        Positive(Decimal(item, "pxDivisor")),
        Date(item, "issueDate", "hasIssueDate"),
        Date(item, "maturityDate", "hasMaturityDate"),
        Date(item, "reportDate"),
        Date(item, "tradingStartDate"),
        ReadIssuer(item),
        String(item, "type"),
        String(item, "ipnCategory"),
        String(item, "indexName"),
        Positive(Decimal(item, "interestRateAsIndexPercentage")),
        Positive(Decimal(item, "interestRate")),
        String(item, "accrualType"),
        String(item, "accrualDayCount"),
        Positive(Decimal(item, "nominalValue")),
        Bool(item, "isTradable"),
        String(item, "earlyTerminationCondition"),
        Bool(item, "isBankIssued"),
        Bool(item, "isConfirmed"),
        Bool(item, "isNaturalPersonIncomeTaxExempt"),
        Bool(item, "isLegalEntityIncomeTaxExempt"),
        Bool(item, "isNaturalPersonIofExempt"),
        Bool(item, "isLegalEntityIofExempt"));

    // The clearing code of a bond held at SELIC is its SELIC code, which other maturities share.
    private static string? CetipCodeInClearing(JsonElement item) =>
        Code(item, "exchange") == SelicExchange ? null : Code(item, "codeInClearing");

    private static NormalizedIssuer? ReadIssuer(JsonElement item)
    {
        var cnpj = Cnpj(item, "issuerTaxPayerCode")
            ?? Cnpj(item, "issuerTaxPayerId")
            ?? Cnpj(item, "issuerCode");
        return NormalizedIssuer.Create(
            cnpj,
            String(item, "issuerName"),
            String(item, "issuerCode"),
            item.TryGetProperty("issuerCountryIsoCode", out var country) ? InoaNormalizer.Country(country) : null);
    }

    private static string? Cnpj(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) ? PayloadValues.Cnpj(value) : null;

    private static string? Code(JsonElement item, string name) => String(item, name)?.ToUpperInvariant();

    private static string? String(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value))
            return null;

        return value.ValueKind switch
        {
            JsonValueKind.String => PayloadValues.Text(value),
            JsonValueKind.Number when value.TryGetInt64(out var number) && number > 0 =>
                number.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    private static int? Lot(JsonElement item)
    {
        var lot = Decimal(item, "tradingRoundLot");
        if (lot is null or <= 0 || lot != decimal.Truncate(lot.Value))
            return null;

        return (int)lot.Value;
    }

    private static decimal? Positive(decimal? value) => value is > 0 ? value : null;

    private static decimal? Decimal(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
            return null;

        return value.TryGetDecimal(out var number) ? number : null;
    }

    private static bool? Bool(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value))
            return null;

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static DateOnly? Date(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) ? InoaNormalizer.CalendarDate(value, hasDate: true) : null;

    private static DateOnly? Date(JsonElement item, string name, string flagName)
    {
        if (!item.TryGetProperty(name, out var value))
            return null;

        var hasDate = true;
        if (item.TryGetProperty(flagName, out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False)
            hasDate = flag.GetBoolean();

        return InoaNormalizer.CalendarDate(value, hasDate);
    }
}
