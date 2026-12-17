using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public class FieldPolicySetTests
{
    private static readonly FieldPolicySet Seed = RegistryDefaults.FieldPolicySet;

    [Fact]
    public void PolicyFor_ReadsTheDocumentByKindName()
    {
        Assert.Equal(
            Seed.Document.PolicyFor(nameof(InstrumentKind.CDB), "fixedIncome.indexPercent"),
            Seed.PolicyFor(InstrumentKind.CDB, "fixedIncome.indexPercent"));
    }

    [Fact]
    public void GroupOf_GroupedPath_ReturnsTheWholeGroup()
    {
        Assert.Equal(
            ["fixedIncome.indexer", "fixedIncome.indexPercent", "fixedIncome.fixedRate"],
            Seed.GroupOf(InstrumentKind.CDB, "fixedIncome.indexPercent"));
    }

    [Fact]
    public void GroupOf_PathOutsideAnyGroup_ResolvesAlone()
    {
        Assert.Equal(["name"], Seed.GroupOf(InstrumentKind.CDB, "name"));
    }
}
