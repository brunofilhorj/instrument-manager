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

    [Fact]
    public void A_target_of_the_register_does_not_release_enrichment_nor_the_other_way_round()
    {
        var register = Profile(Target([], [], SourceMode.Active));
        var enrichment = Profile(EnrichmentTarget([], SourceMode.Active));

        Assert.Equal(SourceMode.Off, ScopeDecider.DecideEnrichment(register, "analysis", [InstrumentKind.Equity]));
        Assert.Equal(SourceMode.Active, ScopeDecider.DecideEnrichment(enrichment, "analysis", [InstrumentKind.Equity]));
        Assert.Equal(SourceMode.Off, ScopeDecider.DecideEnrichment(enrichment, "price", [InstrumentKind.Equity]));
        Assert.Equal(SourceMode.Off, ScopeDecider.Decide(enrichment, InstrumentKind.Equity, "name"));
    }

    [Fact]
    public void Enrichment_follows_the_target_naming_the_kind_and_then_the_most_restrictive()
    {
        var profile = Profile(
            EnrichmentTarget([], SourceMode.Active),
            EnrichmentTarget([InstrumentKind.FII], SourceMode.Active),
            EnrichmentTarget([InstrumentKind.FII], SourceMode.Shadow));

        Assert.Equal(SourceMode.Active, ScopeDecider.DecideEnrichment(profile, "analysis", [InstrumentKind.ETF]));
        Assert.Equal(SourceMode.Shadow, ScopeDecider.DecideEnrichment(profile, "analysis", [InstrumentKind.FII]));
        Assert.Equal(SourceMode.Shadow, ScopeDecider.DecideEnrichment(profile, "analysis", [InstrumentKind.ETF, InstrumentKind.FII]));
    }

    [Fact]
    public void Enrichment_without_instruments_needs_a_target_of_every_kind()
    {
        Assert.Equal(SourceMode.Off, ScopeDecider.DecideEnrichment(
            Profile(EnrichmentTarget([InstrumentKind.FII], SourceMode.Active)), "analysis", []));
        Assert.Equal(SourceMode.Active, ScopeDecider.DecideEnrichment(
            Profile(EnrichmentTarget([], SourceMode.Active)), "analysis", []));
    }

    [Fact]
    public void A_type_is_released_when_some_kind_is_not_off()
    {
        Assert.True(ScopeDecider.ReleasesEnrichment(
            Profile(EnrichmentTarget([], SourceMode.Off), EnrichmentTarget([InstrumentKind.FII], SourceMode.Shadow)), "analysis"));
        Assert.False(ScopeDecider.ReleasesEnrichment(Profile(EnrichmentTarget([], SourceMode.Off)), "analysis"));
        Assert.False(ScopeDecider.ReleasesEnrichment(Profile(Target([], [], SourceMode.Active)), "analysis"));
    }

    [Fact]
    public void SourceTarget_cites_paths_or_enrichment_types()
    {
        Assert.Throws<ArgumentException>(() => new SourceTarget([], ["name"], SourceMode.Active, ["analysis"]));
        Assert.Throws<ArgumentException>(() => new SourceTarget([], [], SourceMode.Active, []));
        Assert.Throws<ArgumentException>(() => new SourceTarget([], [], SourceMode.Active, [" "]));
    }

    private static SourceTarget EnrichmentTarget(InstrumentKind[] kinds, SourceMode mode) =>
        new(kinds, [], mode, ["analysis"]);

    private static SourceProfile Profile(params SourceTarget[] targets) =>
        new("fonte", canCreateInstruments: false, targets);

    private static SourceTarget Target(InstrumentKind[] kinds, string[] pathPrefixes, SourceMode mode) =>
        new(kinds, pathPrefixes, mode);
}
