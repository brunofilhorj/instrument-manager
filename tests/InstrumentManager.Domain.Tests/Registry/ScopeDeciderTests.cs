using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public class ScopeDeciderTests
{
    private const string Cnpj = "issuer.cnpj";

    [Fact]
    public void Decide_WithoutTargets_ReturnsOff()
    {
        var profile = Profile();

        Assert.Equal(SourceMode.Off, ScopeDecider.Decide(profile, InstrumentKind.Equity, "name"));
    }

    [Fact]
    public void Decide_WhenNoTargetCoversTheKind_ReturnsOff()
    {
        var profile = Profile(Target([InstrumentKind.CDB], [], SourceMode.Active));

        Assert.Equal(SourceMode.Off, ScopeDecider.Decide(profile, InstrumentKind.Equity, "name"));
    }

    [Fact]
    public void Decide_WhenNoPrefixCoversThePath_ReturnsOff()
    {
        var profile = Profile(Target([], ["equity"], SourceMode.Active));

        Assert.Equal(SourceMode.Off, ScopeDecider.Decide(profile, InstrumentKind.Equity, "name"));
    }

    [Fact]
    public void Decide_MatchesPrefixBySegment()
    {
        var profile = Profile(Target([], ["issuer"], SourceMode.Active));

        Assert.Equal(SourceMode.Active, ScopeDecider.Decide(profile, InstrumentKind.Equity, "issuer"));
        Assert.Equal(SourceMode.Active, ScopeDecider.Decide(profile, InstrumentKind.Equity, Cnpj));
        Assert.Equal(SourceMode.Off, ScopeDecider.Decide(profile, InstrumentKind.Equity, "issuerName"));
    }

    [Fact]
    public void Decide_LongerPathPrefixWinsOverWholeRecord()
    {
        // Exemplo do 08-preco-e-fontes.md: cadastro em Off, só o CNPJ do emissor em Shadow.
        var profile = Profile(
            Target([], [], SourceMode.Off),
            Target([], [Cnpj], SourceMode.Shadow));

        Assert.Equal(SourceMode.Shadow, ScopeDecider.Decide(profile, InstrumentKind.Equity, Cnpj));
        Assert.Equal(SourceMode.Off, ScopeDecider.Decide(profile, InstrumentKind.Equity, "name"));
    }

    [Fact]
    public void Decide_LongerPathPrefixWinsOverShorterOne()
    {
        var profile = Profile(
            Target([], ["equity"], SourceMode.Active),
            Target([], ["equity.tickSize"], SourceMode.Shadow));

        Assert.Equal(SourceMode.Shadow, ScopeDecider.Decide(profile, InstrumentKind.Equity, "equity.tickSize"));
        Assert.Equal(SourceMode.Active, ScopeDecider.Decide(profile, InstrumentKind.Equity, "equity.lotSize"));
    }

    [Fact]
    public void Decide_PathSpecificityWinsOverKindSpecificity()
    {
        var profile = Profile(
            Target([InstrumentKind.Equity], [], SourceMode.Off),
            Target([], [Cnpj], SourceMode.Shadow));

        Assert.Equal(SourceMode.Shadow, ScopeDecider.Decide(profile, InstrumentKind.Equity, Cnpj));
    }

    [Fact]
    public void Decide_OnSamePath_TargetNamingTheKindWins()
    {
        var profile = Profile(
            Target([], [], SourceMode.Active),
            Target([InstrumentKind.FII], [], SourceMode.Shadow));

        Assert.Equal(SourceMode.Shadow, ScopeDecider.Decide(profile, InstrumentKind.FII, "name"));
        Assert.Equal(SourceMode.Active, ScopeDecider.Decide(profile, InstrumentKind.ETF, "name"));
    }

    [Theory]
    [InlineData(SourceMode.Active, SourceMode.Shadow, SourceMode.Shadow)]
    [InlineData(SourceMode.Shadow, SourceMode.Off, SourceMode.Off)]
    [InlineData(SourceMode.Off, SourceMode.Active, SourceMode.Off)]
    public void Decide_OnEqualSpecificity_MostRestrictiveModeWins(SourceMode first, SourceMode second, SourceMode expected)
    {
        var profile = Profile(
            Target([InstrumentKind.CDB], ["fixedIncome"], first),
            Target([InstrumentKind.CDB], ["fixedIncome"], second));

        Assert.Equal(expected, ScopeDecider.Decide(profile, InstrumentKind.CDB, "fixedIncome.rate"));
    }

    [Fact]
    public void SourceTarget_RejectsBlankPathPrefix()
    {
        Assert.Throws<ArgumentException>(() => Target([], [" "], SourceMode.Active));
    }

    private static SourceProfile Profile(params SourceTarget[] targets) =>
        new("fonte", canCreateInstruments: false, targets);

    private static SourceTarget Target(InstrumentKind[] kinds, string[] pathPrefixes, SourceMode mode) =>
        new(kinds, pathPrefixes, mode);
}
