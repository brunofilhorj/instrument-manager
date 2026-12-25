using System.Text.RegularExpressions;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests;

public partial class InstrumentKindsTests
{
    public static TheoryData<InstrumentKind> FixedIncomeKinds => [.. InstrumentKinds.FixedIncome];

    [Theory]
    [MemberData(nameof(FixedIncomeKinds))]
    public void Every_fixed_income_class_follows_the_cdb_policy(InstrumentKind kind)
    {
        var policies = RegistryDefaults.FieldPolicySet;

        Assert.Equal(policies.ConfiguredPaths(InstrumentKind.CDB), policies.ConfiguredPaths(kind));
        foreach (var path in policies.ConfiguredPaths(InstrumentKind.CDB))
        {
            Assert.Equal(policies.PolicyFor(InstrumentKind.CDB, path), policies.PolicyFor(kind, path));
            Assert.Equal(policies.GroupOf(InstrumentKind.CDB, path), policies.GroupOf(kind, path));
        }
    }

    [Fact]
    public void Only_fixed_income_classes_take_the_fixed_income_extension()
    {
        var extension = new FixedIncomeExtension(
            ExtensionJson.SchemaVersion,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

        Assert.Equal(InstrumentKinds.FixedIncome, Enum.GetValues<InstrumentKind>().Where(extension.BelongsTo));
    }

    /// <summary>The web keeps its own copy of the list, and a profile with a class it does not know opens as raw JSON.</summary>
    [Fact]
    public void Admin_web_knows_every_class()
    {
        var source = File.ReadAllText(RepositoryFile("src/InstrumentManager.Admin.Web/src/registry/profile.ts"));

        var list = KindList().Match(source);

        Assert.True(list.Success, "InstrumentKinds was not found in profile.ts.");
        Assert.Equal(
            Enum.GetNames<InstrumentKind>(),
            QuotedName().Matches(list.Groups[1].Value).Select(match => match.Groups[1].Value));
    }

    [GeneratedRegex(@"export const InstrumentKinds = \[(.*?)\] as const", RegexOptions.Singleline)]
    private static partial Regex KindList();

    [GeneratedRegex("'([^']+)'")]
    private static partial Regex QuotedName();

    private static string RepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"{relativePath} not found from {AppContext.BaseDirectory}.");
    }
}
