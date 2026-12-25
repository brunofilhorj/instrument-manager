using System.Text.Json;
using InstrumentManager.Domain;

namespace InstrumentManager.Domain.Tests;

public class KindResolverTests
{
    [Fact]
    public void Idkaetf11_is_an_etf_despite_the_debt_category()
    {
        var (cfi, asset, category, type, debtCategory) = Read("debts-etf-idkaetf11.json");

        var result = KindResolver.Resolve(cfi, asset, category, type, debtCategory);

        Assert.Equal("CIOIRU", cfi);
        Assert.Equal("FixedIncomeEtf", asset);
        Assert.Equal("Debt", category);
        Assert.Equal(InstrumentKind.ETF, result.Kind);
        Assert.Equal(KindOutcome.Resolved, result.Outcome);
        Assert.Null(result.FixedIncomeType);
    }

    [Fact]
    public void Equity_sample_and_cdb_sample_follow_the_same_rules()
    {
        var equity = Read("equities.json");
        var cdb = Read("cdb-cdbr260086u.json");

        Assert.Equal(InstrumentKind.Equity, KindResolver.Resolve(equity.Cfi, equity.Asset, equity.Category).Kind);
        Assert.Equal(InstrumentKind.CDB, KindResolver.Resolve(cdb.Cfi, cdb.Asset, cdb.Category, cdb.Type, cdb.DebtCategory).Kind);
    }

    [Fact]
    public void Disagreement_between_the_class_signals_is_refused()
    {
        var result = KindResolver.Resolve("ESVUFR", "FixedIncomeEtf", "Equity");

        Assert.Null(result.Kind);
        Assert.Equal(KindOutcome.Unsupported, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Theory]
    [InlineData("CDB", "BankCd", InstrumentKind.CDB, FixedIncomeType.CDB)]
    [InlineData("LF", "FinancialBill", InstrumentKind.LF, FixedIncomeType.LF)]
    [InlineData("LCI", null, InstrumentKind.LCI, FixedIncomeType.LCI)]
    [InlineData("LCA", null, InstrumentKind.LCA, FixedIncomeType.LCA)]
    [InlineData("LCD", null, InstrumentKind.LCD, FixedIncomeType.LCD)]
    [InlineData("CRI", "RealStateReceivableCertificates", InstrumentKind.CRI, FixedIncomeType.CRI)]
    [InlineData("CRA", "AgribusinessReceivableCertificates", InstrumentKind.CRA, FixedIncomeType.CRA)]
    [InlineData("DEB", null, InstrumentKind.Debenture, FixedIncomeType.Debenture)]
    [InlineData("Lft", "Bonds", InstrumentKind.GovernmentBond, FixedIncomeType.LFT)]
    [InlineData("NtnB", "Bonds", InstrumentKind.GovernmentBond, FixedIncomeType.NTNB)]
    public void Debt_takes_the_class_from_its_type(
        string type, string? expectedCategory, InstrumentKind kind, FixedIncomeType fixedIncomeType)
    {
        foreach (var category in new[] { expectedCategory, null, "Unset", "Undefined", "SomethingNew" })
        {
            var result = KindResolver.Resolve(null, null, "Debt", type, category);

            Assert.Equal(KindResolution.Of(kind, fixedIncomeType), result);
        }
    }

    [Theory]
    [InlineData("LF", "BankCd")]
    [InlineData("LCA", "BankCd")]
    [InlineData("NtnB", "FinancialBill")]
    public void Debt_category_of_another_product_is_a_contradiction(string type, string category)
    {
        var result = KindResolver.Resolve(null, null, "Debt", type, category);

        Assert.Equal(KindOutcome.Contradiction, result.Outcome);
        Assert.Null(result.Kind);
        Assert.Contains(type, result.Reason, StringComparison.Ordinal);
        Assert.Contains(category, result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "ausente")]
    [InlineData("Unset", "ausente")]
    [InlineData("Ltn", "Ltn")]
    public void Debt_without_a_known_type_is_refused_even_when_the_category_suggests_a_class(string? type, string inReason)
    {
        var result = KindResolver.Resolve(null, null, "Debt", type, "BankCd");

        Assert.Equal(KindOutcome.Unsupported, result.Outcome);
        Assert.Contains(inReason, result.Reason, StringComparison.Ordinal);
    }

    private static (string? Cfi, string? Asset, string? Category, string? Type, string? DebtCategory) Read(string fileName)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(SamplePath(fileName)));
        var root = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement[0]
            : document.RootElement;
        return (
            Text(root, "cfiCode"),
            Text(root, "consolidatedAssetCode"),
            Text(root, "instrumentCategory"),
            Text(root, "type"),
            Text(root, "ipnCategory"));
    }

    private static string? Text(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return value.GetString();
    }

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
