using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public class RegistryDefaultsTests
{
    [Theory]
    [InlineData(InstrumentKind.Equity)]
    [InlineData(InstrumentKind.Unit)]
    [InlineData(InstrumentKind.BDR)]
    [InlineData(InstrumentKind.FII)]
    [InlineData(InstrumentKind.ETF)]
    [InlineData(InstrumentKind.CDB)]
    public void InoaProfile_IsActiveForEveryPathOfThePhaseKinds(InstrumentKind kind)
    {
        Assert.Equal(SourceMode.Active, ScopeDecider.Decide(RegistryDefaults.InoaProfile, kind, "name"));
        Assert.Equal(SourceMode.Active, ScopeDecider.Decide(RegistryDefaults.InoaProfile, kind, "identifiers.ISIN"));
    }

    [Fact]
    public void InoaProfile_IsOffForFund_LikeThePhaseZeroGuard()
    {
        Assert.Equal(SourceMode.Off, ScopeDecider.Decide(RegistryDefaults.InoaProfile, InstrumentKind.Fund, "name"));
    }

    [Fact]
    public void InoaProfile_CreatesInstrumentsAndHasNoFreshnessSla()
    {
        Assert.Equal(KnownSources.Inoa, RegistryDefaults.InoaProfile.SourceId);
        Assert.True(RegistryDefaults.InoaProfile.CanCreateInstruments);
        Assert.Null(RegistryDefaults.InoaProfile.FreshnessSla);
    }

    [Fact]
    public void FieldPolicySet_IsTheSeed()
    {
        var seed = FieldPolicySeed.Load();

        Assert.Equal(FieldPolicySeed.Serialize(seed), FieldPolicySeed.Serialize(RegistryDefaults.FieldPolicySet.Document));
    }

    [Fact]
    public void RetentionPolicy_KeepsTheSevenDayInboxAndEverythingElse()
    {
        var retention = RegistryDefaults.RetentionPolicy;

        Assert.Equal(7, retention.CandidateInboxDays);
        Assert.Equal(0, retention.OutboxDays);
        Assert.Equal(SourceRetention.KeepAll(KnownSources.Inoa), retention.ForSource(KnownSources.Inoa));
    }

    [Fact]
    public void CurationSla_DoesNotEscalate()
    {
        Assert.Empty(RegistryDefaults.CurationSla.StepsFor(Criticality.Critical, InstrumentKind.Equity));
    }
}
