using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

/// <summary>
/// Caso 13 do <c>04-survivorship.md</c> no Domain: o que uma versão nova da política obriga a recalcular.
/// </summary>
public class FieldPolicyDiffTests
{
    private static readonly FieldPolicySet Seed = RegistryDefaults.FieldPolicySet;

    [Fact]
    public void Between_SamePolicy_RecalculatesNothing()
    {
        Assert.Empty(FieldPolicyDiff.Between(Seed, new FieldPolicySet(Seed.Document)));
    }

    [Fact]
    public void Between_SourceOrderChanged_RecalculatesEveryPathOfEveryCoveredKind()
    {
        var demoted = new FieldPolicySet(Seed.Document with { SourceOrder = ["beta", "alpha", "inoa"] });

        var targets = FieldPolicyDiff.Between(Seed, demoted);

        Assert.All(targets, target => Assert.True(target.AllPaths));
        Assert.Equal(Enum.GetValues<InstrumentKind>().Where(Seed.Covers), targets.Select(target => target.Kind));
    }

    [Fact]
    public void Between_FieldOverrideChanged_RecalculatesOnlyThatPathInThatClass()
    {
        var changed = WithOverride("Equity", new FieldPolicyOverride("name", null, ["beta", "inoa"], null, null, null, null, null));

        var targets = FieldPolicyDiff.Between(Seed, changed);

        Assert.Equal(
            [InstrumentKind.Equity, InstrumentKind.BDR, InstrumentKind.FII, InstrumentKind.ETF],
            targets.Select(target => target.Kind));
        Assert.All(targets, target => Assert.False(target.AllPaths));
        Assert.All(targets, target => Assert.Equal(["name"], target.Paths));
    }

    [Fact]
    public void Between_GroupedPathChanged_RecalculatesTheWholeGroup()
    {
        var changed = WithOverride(
            "FixedIncome",
            new FieldPolicyOverride("fixedIncome.indexPercent", Criticality.Normal, null, null, null, null, null, null));

        var targets = FieldPolicyDiff.Between(Seed, changed);

        Assert.Equal(InstrumentKinds.FixedIncome, targets.Select(target => target.Kind));
        Assert.All(targets, target => Assert.Equal(
            ["fixedIncome.fixedRate", "fixedIncome.indexPercent", "fixedIncome.indexer"], target.Paths));
    }

    [Fact]
    public void Between_ClassNewToThePolicy_RecalculatesAllPathsOfNewKindsAndTheNewPathsOfSharedKinds()
    {
        var withoutFunds = new FieldPolicySet(Seed.Document with
        {
            Classes = Seed.Document.Classes.Where(assetClass => assetClass.Name != "Fund").ToArray(),
        });

        var targets = FieldPolicyDiff.Between(withoutFunds, Seed).ToDictionary(target => target.Kind);

        Assert.Equal([InstrumentKind.FII, InstrumentKind.ETF, InstrumentKind.Fund], targets.Keys);
        Assert.Equal(PolicyRecalculationTarget.AllPathsOf(InstrumentKind.Fund), targets[InstrumentKind.Fund]);
        Assert.Contains("fund.cnpj", targets[InstrumentKind.FII].Paths);
        Assert.DoesNotContain("name", targets[InstrumentKind.FII].Paths);
    }

    /// <summary>A semente com o override do caminho trocado (ou incluído) na classe.</summary>
    private static FieldPolicySet WithOverride(string className, FieldPolicyOverride field) =>
        new(Seed.Document with
        {
            Classes = Seed.Document.Classes
                .Select(assetClass => assetClass.Name != className
                    ? assetClass
                    : assetClass with
                    {
                        Fields = assetClass.Fields.Where(existing => existing.Path != field.Path).Append(field).ToArray(),
                    })
                .ToArray(),
        });
}
