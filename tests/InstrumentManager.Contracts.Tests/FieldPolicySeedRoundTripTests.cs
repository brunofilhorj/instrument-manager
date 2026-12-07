using System.Text;
using InstrumentManager.Contracts;

namespace InstrumentManager.Contracts.Tests;

public class FieldPolicySeedRoundTripTests
{
    [Fact]
    public void Serialize_then_load_preserves_the_seed()
    {
        var original = FieldPolicySeed.Load();
        var json = FieldPolicySeed.Serialize(original);

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var restored = FieldPolicySeed.Load(stream);

        Assert.Equal(json, FieldPolicySeed.Serialize(restored));
        Assert.Equal(FieldPolicySeed.SchemaVersion, restored.SchemaVersion);
        Assert.Equal(original.SourceOrder, restored.SourceOrder);
        Assert.Equal(["Equity", "FixedIncome", "Fund"], restored.Classes.Select(assetClass => assetClass.Name));

        AssertSamePolicy(original, restored, "Equity", "identifiers.ISIN");
        AssertSamePolicy(original, restored, "Equity", "equity.tickSize");
        AssertSamePolicy(original, restored, "CDB", "fixedIncome.indexPercent");
        AssertSamePolicy(original, restored, "CDB", "fixedIncome.issueDate");
        AssertSamePolicy(original, restored, "Fund", "fund.cnpj");
        AssertSamePolicy(original, restored, "Equity", "unlisted.path");

        Assert.Equal("identifiers", restored.GroupId("Equity", "identifiers.TICKER"));
        Assert.Equal("lotTick", restored.GroupId("Equity", "equity.lotSize"));
        Assert.Equal("rate", restored.GroupId("CDB", "fixedIncome.fixedRate"));
        Assert.Null(restored.GroupId("Fund", "fund.cnpj"));
    }

    [Fact]
    public void Serialized_seed_uses_the_policy_wire_names()
    {
        var json = FieldPolicySeed.Serialize(FieldPolicySeed.Load());

        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"sourceOrder\"", json, StringComparison.Ordinal);
        Assert.Contains("\"criticality\": \"Critical\"", json, StringComparison.Ordinal);
        Assert.Contains("\"strategy\": \"PriorityThenFreshness\"", json, StringComparison.Ordinal);
        Assert.Contains("\"mutability\": \"ImmutableAfterIssue\"", json, StringComparison.Ordinal);
        Assert.Contains("\"tolerance\": 0.0001", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Criticality\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"SchemaVersion\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Round_trip_keeps_fixed_income_overrides()
    {
        var json = FieldPolicySeed.Serialize(FieldPolicySeed.Load());
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var policy = FieldPolicySeed.Load(stream).PolicyFor("CDB", "fixedIncome.indexPercent");

        Assert.Equal(Criticality.Critical, policy.Criticality);
        Assert.Equal(Mutability.ImmutableAfterIssue, policy.Mutability);
        Assert.Equal(0.0001m, policy.Tolerance);
        Assert.Equal(SurvivorshipStrategy.PriorityThenFreshness, policy.Strategy);
        Assert.Equal(["inoa"], policy.SourceOrder);
        Assert.Null(policy.MaxAge);
        Assert.Equal(0, policy.MinConfidence);
    }

    private static void AssertSamePolicy(
        FieldPolicyDocument original,
        FieldPolicyDocument restored,
        string kind,
        string path)
    {
        var left = original.PolicyFor(kind, path);
        var right = restored.PolicyFor(kind, path);
        Assert.Equal(left.Path, right.Path);
        Assert.Equal(left.Criticality, right.Criticality);
        Assert.Equal(left.SourceOrder, right.SourceOrder);
        Assert.Equal(left.MaxAge, right.MaxAge);
        Assert.Equal(left.MinConfidence, right.MinConfidence);
        Assert.Equal(left.Tolerance, right.Tolerance);
        Assert.Equal(left.Strategy, right.Strategy);
        Assert.Equal(left.Mutability, right.Mutability);
    }
}
