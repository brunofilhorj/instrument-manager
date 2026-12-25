using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InstrumentManager.Domain;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

/// <summary>The class of each <c>Debt</c> item, over the certification sample.</summary>
public class InoaDebtTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 24, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 24);

    private static readonly JsonArray Sample =
        JsonNode.Parse(File.ReadAllBytes(SamplePath("2026-12-24/debts.json")))!.AsArray();

    [Theory]
    [InlineData("NTN-B_760199@20261201", InstrumentKind.GovernmentBond, "NTN-B")]
    [InlineData("NTN-B_760199@20261203", InstrumentKind.GovernmentBond, "NTN-B")]
    [InlineData("LFT_210100@20261204", InstrumentKind.GovernmentBond, "LFT")]
    [InlineData("CDBX26019B8", InstrumentKind.CDB, "CDB")]
    [InlineData("LF0026004SG", InstrumentKind.LF, "LF")]
    [InlineData("26L00001427", InstrumentKind.LCA, "LCA")]
    [InlineData("26L0LCD80LO", InstrumentKind.LCD, "LCD")]
    [InlineData("26K0018543", InstrumentKind.CRI, "CRI")]
    [InlineData("CRA02600335", InstrumentKind.CRA, "CRA")]
    [InlineData("BNWT81", InstrumentKind.Debenture, "Debenture")]
    [InlineData("ADAG12", InstrumentKind.Debenture, "Debenture")]
    public void Otc_and_government_bonds_get_the_class_of_their_product(string symbol, InstrumentKind kind, string type)
    {
        var set = Assert.Single(Map(Item(symbol))).ClaimSet;

        Assert.NotNull(set);
        Assert.Equal(kind, set.Kind);
        Assert.Equal(type, TypeOf(set));
        Assert.Contains(set.Claims, claim => claim.Path == "fixedIncome.maturityDate");
        Assert.DoesNotContain(set.Claims, claim => claim.Path == "maturityDate");
    }

    [Fact]
    public void The_whole_sample_has_eleven_bonds_two_etf_lines_and_five_refused_exchange_lines()
    {
        var results = Map([.. Sample.Select(item => item!.DeepClone())]);

        var sets = results.Where(result => result.ClaimSet is not null).Select(result => result.ClaimSet!).ToArray();
        Assert.Equal(11, sets.Count(set => set.Kind.IsFixedIncome()));
        Assert.Equal(2, sets.Count(set => set.Kind == InstrumentKind.ETF));
        Assert.Equal(13, sets.Length);

        var refused = results.Where(result => result.ClaimSet is null).ToArray();
        Assert.Equal(5, refused.Length);
        Assert.All(refused, result =>
        {
            Assert.Equal(MappingDiscard.Unmapped, result.Discard);
            Assert.Equal("Debt sem type (ausente ou Unset).", result.Reason);
        });
        Assert.Equal(5, Sample.Count(item => item!["symbol"]!.GetValue<string>().StartsWith("AGXY-", StringComparison.Ordinal)));
    }

    [Fact]
    public void Type_that_contradicts_the_category_goes_to_quarantine_naming_the_item()
    {
        var item = Item("LF0026004SG");
        item["ipnCategory"] = "BankCd";

        var result = Assert.Single(Map(item));

        Assert.Null(result.ClaimSet);
        Assert.Equal(MappingDiscard.Quarantined, result.Discard);
        Assert.Equal("LF0026004SG: type LF contradiz ipnCategory BankCd.", result.Reason);
    }

    [Fact]
    public void Unknown_type_is_refused_with_the_value_received()
    {
        var item = Item("LFT_210100@20261204");
        item["type"] = "Ltn";

        var result = Assert.Single(Map(item));

        Assert.Equal(MappingDiscard.Unmapped, result.Discard);
        Assert.Contains("Ltn", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>There is no LCI in the samples: this one is the LCA with the type changed.</summary>
    [Fact]
    public void Synthetic_lci_follows_the_lca_rule()
    {
        var item = Item("26L00001427");
        item["type"] = "LCI";
        item["bondTypeName"] = "LCI";

        var set = Assert.Single(Map(item)).ClaimSet;

        Assert.NotNull(set);
        Assert.Equal(InstrumentKind.LCI, set.Kind);
        Assert.Equal("LCI", TypeOf(set));
    }

    [Fact]
    public void Government_bond_is_identified_by_selic_code_and_maturity_and_has_no_cetip_code()
    {
        var set = Assert.Single(Map(Item("NTN-B_760199@20261201"))).ClaimSet!;

        Assert.Equal(["760199@20261201"], ValuesOf(set, IdentifierType.SELIC_CODE));
        Assert.Empty(ValuesOf(set, IdentifierType.CETIP_CODE));
        Assert.Contains(set.Claims, claim =>
            claim.Path == "identifiers.SELIC_CODE" && claim.Value.GetString() == "760199@20261201");
    }

    [Fact]
    public void Government_bond_without_maturity_has_no_selic_alias()
    {
        var item = Item("NTN-B_760199@20261201");
        item["hasMaturityDate"] = false;

        var set = Assert.Single(Map(item)).ClaimSet!;

        Assert.Empty(ValuesOf(set, IdentifierType.SELIC_CODE));
        Assert.Empty(ValuesOf(set, IdentifierType.CETIP_CODE));
    }

    [Fact]
    public void Clearing_code_outside_selic_still_stands_in_for_the_cetip_code()
    {
        var item = Item("CDBX26019B8");
        item["cetipCode"] = null;

        var set = Assert.Single(Map(item)).ClaimSet!;

        Assert.Equal(["CDBX26019B8"], ValuesOf(set, IdentifierType.CETIP_CODE));
    }

    [Theory]
    [InlineData("BNWT81", "PRE", null, "1", "CalendarDays", 360)]
    [InlineData("ADAG12", "PRE", null, "15.01", "BusinessDays", 252)]
    [InlineData("LF0026004SG", "CDI", "100", "1.3", "BusinessDays", 252)]
    [InlineData("26L00001427", "CDI", "112.21", null, "BusinessDays", 252)]
    public void Rate_and_day_count_follow_the_index(
        string symbol, string indexer, string? indexPercent, string? fixedRate, string dayCount, int dayCountBase)
    {
        var set = Assert.Single(Map(Item(symbol))).ClaimSet!;

        Assert.Equal(indexer, ValueOf(set, "fixedIncome.indexer")?.GetString());
        Assert.Equal(Number(indexPercent), ValueOf(set, "fixedIncome.indexPercent")?.GetDecimal());
        Assert.Equal(Number(fixedRate), ValueOf(set, "fixedIncome.fixedRate")?.GetDecimal());
        var accrual = ValueOf(set, "fixedIncome.accrual")!.Value;
        Assert.Equal("Compound", accrual.GetProperty("compounding").GetString());
        Assert.Equal(dayCount, accrual.GetProperty("dayCount").GetString());
        Assert.Equal(dayCountBase, accrual.GetProperty("dayCountBase").GetInt32());
    }

    [Theory]
    [InlineData("NTN-B_760199@20261201")]
    [InlineData("LFT_210100@20261204")]
    public void Missing_index_is_not_deduced_from_the_product(string symbol)
    {
        var set = Assert.Single(Map(Item(symbol))).ClaimSet!;

        foreach (var path in new[] { "indexer", "indexPercent", "fixedRate", "accrual" })
            Assert.Null(ValueOf(set, "fixedIncome." + path));
    }

    [Fact]
    public void Unknown_index_has_no_claim_and_plain_calendar_days_have_no_base()
    {
        var item = Item("26L00001427");
        item["indexName"] = "IGPM";
        item["accrualDayCount"] = "CalendarDays";

        var set = Assert.Single(Map(item)).ClaimSet!;

        Assert.Null(ValueOf(set, "fixedIncome.indexer"));
        var accrual = ValueOf(set, "fixedIncome.accrual")!.Value;
        Assert.Equal("CalendarDays", accrual.GetProperty("dayCount").GetString());
        Assert.False(accrual.TryGetProperty("dayCountBase", out _));
    }

    private static JsonElement? ValueOf(InstrumentClaimSet set, string path) =>
        set.Claims.SingleOrDefault(claim => claim.Path == path)?.Value;

    private static decimal? Number(string? text) =>
        text is null ? null : decimal.Parse(text, CultureInfo.InvariantCulture);

    private static IEnumerable<string> ValuesOf(InstrumentClaimSet set, IdentifierType type) =>
        set.Identifiers.Where(identifier => identifier.Type == type).Select(identifier => identifier.Value);

    private static string? TypeOf(InstrumentClaimSet set) =>
        Assert.Single(set.Claims, claim => claim.Path == "fixedIncome.type").Value.GetString();

    private static JsonNode Item(string symbol) =>
        Assert.Single(Sample, item => item!["symbol"]!.GetValue<string>() == symbol)!.DeepClone();

    private static MappingResult[] Map(params JsonNode[] items) =>
        new InoaMapper().Map(
            new RawEnvelope(
                KnownSources.Inoa,
                "batch",
                InoaFormats.Json,
                Encoding.UTF8.GetBytes(new JsonArray(items).ToJsonString()),
                ObservedAt,
                null,
                new Dictionary<string, string>()),
            Today).ToArray();

    private static string SamplePath(string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa", fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"Sample {fileName} not found from {AppContext.BaseDirectory}.");
    }
}
