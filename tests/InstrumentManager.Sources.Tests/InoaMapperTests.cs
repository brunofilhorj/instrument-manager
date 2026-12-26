using System.Text.Json;
using InstrumentManager.Domain;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

public class InoaMapperTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);

    private readonly InoaMapper _mapper = new();

    [Fact]
    public void Enbr3f_maps_identifiers_share_class_and_drops_sentinels()
    {
        var set = Map("equities.json");

        Assert.Equal(InstrumentKind.Equity, set.Kind);
        Assert.Equal(ObservedAt, set.ObservedAt);
        Assert.Equal("ENBR", set.Issuer!.Code);
        Assert.Equal("EDP - ENERGIAS DO BRASIL S.A.", set.Issuer.Name);
        Assert.Null(set.Issuer.Cnpj);

        AssertIdentifier(set, IdentifierType.B3_SECURITY_ID, "100000181903");
        AssertIdentifier(set, IdentifierType.ISIN, "BRENBRACNOR2");
        AssertIdentifier(set, IdentifierType.TICKER, "ENBR3F", "XBSP");
        Assert.Equal("ON", Text(set, "equity.shareClass"));
        Assert.Equal("ON NM", Text(set, "equity.specification"));
        Assert.Equal("ENERGIAS BR ON NM", Text(set, "name"));
        Assert.Equal("800200050000", Text(set, "equity.sector"));
        Assert.DoesNotContain(set.Claims, claim => claim.Path == "equity.lotSize");
        Assert.DoesNotContain(set.Claims, claim => claim.Path is "author" or "lastEditor" or "lastPrice");
        Assert.DoesNotContain(set.Claims, claim => claim.Value.ValueKind == JsonValueKind.String && claim.Value.GetString()!.Contains('@'));
    }

    [Fact]
    public void Line_carries_the_report_and_trading_dates_of_the_security_id()
    {
        var set = Map("equities.json");

        Assert.Equal(new TradingLine("100000181903", new DateOnly(2026, 12, 4), new DateOnly(2026, 4, 16)), set.Line);
        Assert.Equal(
            new DateOnly(2026, 4, 16),
            set.NormalizedIdentifiers().Single(id => id.Type == IdentifierType.B3_SECURITY_ID).ValidFrom);
        Assert.All(
            set.NormalizedIdentifiers().Where(id => id.Type != IdentifierType.B3_SECURITY_ID),
            id => Assert.Null(id.ValidFrom));
    }

    [Fact]
    public void Cdb_maps_fixed_income_terms_issuer_and_cetip()
    {
        var set = Map("cdb-cdbr260086u.json");

        Assert.Equal(InstrumentKind.CDB, set.Kind);
        Assert.Equal("05000005000138", set.Issuer!.Cnpj);
        Assert.Equal("BR", set.Issuer.Country);
        Assert.Equal("RIOBM", set.Issuer.Name);
        AssertIdentifier(set, IdentifierType.CETIP_CODE, "CDBR260086U", "CETP");
        Assert.DoesNotContain(set.Identifiers, id => id.Type == IdentifierType.ISIN);

        Assert.Equal("CDB", Text(set, "fixedIncome.type"));
        Assert.Equal("CDI", Text(set, "fixedIncome.indexer"));
        Assert.Equal(103.5m, Number(set, "fixedIncome.indexPercent"));
        Assert.Equal("2026-10-28", Text(set, "fixedIncome.issueDate"));
        Assert.Equal("2027-01-29", Text(set, "fixedIncome.maturityDate"));
        Assert.Equal(1000m, Number(set, "fixedIncome.nominalValue"));
        Assert.Equal("05000005000138", Text(set, "issuer.cnpj"));
        Assert.False(Flag(set, "fixedIncome.isTradable"));
        Assert.Equal("Compound", Object(set, "fixedIncome.accrual").GetProperty("compounding").GetString());
        Assert.Equal("BusinessDays", Object(set, "fixedIncome.accrual").GetProperty("dayCount").GetString());
        Assert.Equal(252, Object(set, "fixedIncome.accrual").GetProperty("dayCountBase").GetInt32());
        Assert.False(Object(set, "fixedIncome.taxExemptions").GetProperty("pfIncome").GetBoolean());
        Assert.DoesNotContain(set.Claims, claim => claim.Path == "fixedIncome.fixedRate");
        Assert.DoesNotContain(set.Claims, claim => claim.Path is "lastPrice" or "author" or "lastEditor");
    }

    [Fact]
    public void Idkaetf11_is_an_etf_and_not_fixed_income()
    {
        var set = Map("debts-etf-idkaetf11.json");

        Assert.Equal(InstrumentKind.ETF, set.Kind);
        AssertIdentifier(set, IdentifierType.TICKER, "IDKAETF11", "CETP");
        Assert.Equal("BR", set.Issuer!.Country);
        Assert.DoesNotContain(set.Claims, claim => claim.Path.StartsWith("fixedIncome.", StringComparison.Ordinal));
        Assert.DoesNotContain(set.Claims, claim => claim.Path == "equity.shareClass");
        Assert.Equal("57055305000118", Text(set, "fund.cnpj"));
    }

    [Theory]
    [InlineData("PETR11", null, "UNIT", "Unit")]
    [InlineData("AAPB34", null, "BDR", "BDR")]
    [InlineData("ENBR3F", null, "ON", "Equity")]
    [InlineData("PETR4", "PN", "PN", "Equity")]
    public void Equity_structure_distinguishes_unit_bdr_and_share_class(
        string symbol,
        string? specification,
        string shareClass,
        string kind)
    {
        var specificationJson = specification is null ? "null" : $"\"{specification}\"";
        var json = $$"""
            {
              "symbol": "{{symbol}}",
              "cfiCode": "ESVUFR",
              "consolidatedAssetCode": "Stocks",
              "instrumentCategory": "Equity",
              "specification": {{specificationJson}}
            }
            """;
        var set = MapOne(System.Text.Encoding.UTF8.GetBytes(json));

        Assert.Equal(Enum.Parse<InstrumentKind>(kind), set.Kind);
        Assert.Equal(shareClass, Text(set, "equity.shareClass"));
    }

    private InstrumentClaimSet Map(string fileName) => MapOne(File.ReadAllBytes(SamplePath(fileName)));

    private InstrumentClaimSet MapOne(byte[] payload)
    {
        var envelope = new RawEnvelope(
            KnownSources.Inoa,
            "batch",
            InoaFormats.Json,
            payload,
            ObservedAt,
            null,
            new Dictionary<string, string>());

        return Assert.Single(_mapper.Map(envelope, Today).ClaimSets());
    }

    private static void AssertIdentifier(InstrumentClaimSet set, IdentifierType type, string value, string? venue = null)
    {
        var identifier = Assert.Single(set.Identifiers, candidate => candidate.Type == type);
        Assert.Equal(value, identifier.Value);
        Assert.Equal(venue, identifier.Venue);
    }

    private static string? Text(InstrumentClaimSet set, string path) =>
        Claim(set, path).Value.GetString();

    private static decimal Number(InstrumentClaimSet set, string path) =>
        Claim(set, path).Value.GetDecimal();

    private static bool Flag(InstrumentClaimSet set, string path) =>
        Claim(set, path).Value.GetBoolean();

    private static JsonElement Object(InstrumentClaimSet set, string path) =>
        Claim(set, path).Value;

    private static Claim Claim(InstrumentClaimSet set, string path) =>
        Assert.Single(set.Claims, claim => claim.Path == path);

    private static string SamplePath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Amostra {fileName} não encontrada a partir de {AppContext.BaseDirectory}.");
    }
}
