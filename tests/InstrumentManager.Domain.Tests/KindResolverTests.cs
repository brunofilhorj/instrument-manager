using System.Text.Json;
using InstrumentManager.Domain;

namespace InstrumentManager.Domain.Tests;

public class KindResolverTests
{
    [Fact]
    public void Idkaetf11_is_an_etf_despite_the_debt_category()
    {
        var (cfi, asset, category) = Read("debts-etf-idkaetf11.json");

        var result = KindResolver.Resolve(cfi, asset, category);

        Assert.Equal("CIOIRU", cfi);
        Assert.Equal("FixedIncomeEtf", asset);
        Assert.Equal("Debt", category);
        Assert.Equal(InstrumentKind.ETF, result.Kind);
        Assert.False(result.IsQuarantine);
    }

    [Fact]
    public void Equity_sample_and_cdb_sample_follow_the_same_rules()
    {
        var equity = Read("equities.json");
        var cdb = Read("cdb-cdbr260086u.json");

        Assert.Equal(InstrumentKind.Equity, KindResolver.Resolve(equity.Cfi, equity.Asset, equity.Category).Kind);
        Assert.Equal(InstrumentKind.CDB, KindResolver.Resolve(cdb.Cfi, cdb.Asset, cdb.Category).Kind);
    }

    [Fact]
    public void Disagreement_is_a_quarantine_signal()
    {
        var result = KindResolver.Resolve("ESVUFR", "FixedIncomeEtf", "Equity");

        Assert.Null(result.Kind);
        Assert.True(result.IsQuarantine);
        Assert.False(string.IsNullOrWhiteSpace(result.Conflict));
    }

    private static (string? Cfi, string? Asset, string? Category) Read(string fileName)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(SamplePath(fileName)));
        var root = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement[0]
            : document.RootElement;
        return (Text(root, "cfiCode"), Text(root, "consolidatedAssetCode"), Text(root, "instrumentCategory"));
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
