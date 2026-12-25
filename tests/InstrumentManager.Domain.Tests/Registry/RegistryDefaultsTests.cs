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
    [InlineData(InstrumentKind.LF)]
    [InlineData(InstrumentKind.Debenture)]
    [InlineData(InstrumentKind.GovernmentBond)]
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
    public void InoaProfile_CreatesInstrumentsAndHasTwentySixHourFreshnessSla()
    {
        Assert.Equal(KnownSources.Inoa, RegistryDefaults.InoaProfile.SourceId);
        Assert.True(RegistryDefaults.InoaProfile.CanCreateInstruments);
        Assert.Equal(TimeSpan.FromHours(26), RegistryDefaults.InoaProfile.FreshnessSla);
    }

    [Fact]
    public void NelogicaProfile_HasNoFreshnessSla()
    {
        Assert.Null(RegistryDefaults.NelogicaProfile.FreshnessSla);
        Assert.Null(RegistryDefaults.NelogicaProfileForEnvironment("Local").FreshnessSla);
    }

    [Fact]
    public void FieldPolicySet_IsTheSeed()
    {
        var seed = FieldPolicySeed.Load();

        Assert.Equal(FieldPolicySeed.Serialize(seed), FieldPolicySeed.Serialize(RegistryDefaults.FieldPolicySet.Document));
    }

    [Fact]
    public void RetentionPolicy_KeepsTheSevenDayInboxAndThePhaseOneBatchDeadlines()
    {
        var retention = RegistryDefaults.RetentionPolicy;
        var inoa = retention.ForSource(KnownSources.Inoa);
        var nelogica = retention.ForSource(KnownSources.Nelogica);

        Assert.Equal(7, retention.CandidateInboxDays);
        Assert.Equal(0, retention.OutboxDays);
        Assert.Equal(RegistryDefaults.BatchWithCadastralChangeDays, inoa.BatchWithCadastralChangeDays);
        Assert.Equal(RegistryDefaults.BatchWithoutCadastralChangeDays, inoa.BatchWithoutCadastralChangeDays);
        Assert.Equal(inoa.BatchWithCadastralChangeDays, nelogica.BatchWithCadastralChangeDays);
        Assert.Equal(inoa.BatchWithoutCadastralChangeDays, nelogica.BatchWithoutCadastralChangeDays);
        Assert.Equal(
            new SourceRetention("nova", inoa.BatchWithCadastralChangeDays, inoa.BatchWithoutCadastralChangeDays),
            retention.ForSource("nova"));
    }

    [Fact]
    public void CurationSla_UsesThePhaseOneDeadlines()
    {
        var critical = RegistryDefaults.CurationSla.StepsFor(Criticality.Critical, InstrumentKind.Equity);
        var normal = RegistryDefaults.CurationSla.StepsFor(Criticality.Normal, InstrumentKind.CDB);
        var low = RegistryDefaults.CurationSla.StepsFor(Criticality.Low, InstrumentKind.FII);

        Assert.Equal(
            [TimeSpan.FromHours(2), TimeSpan.FromHours(4), TimeSpan.FromDays(1)],
            critical.Select(step => step.After));
        Assert.Equal(
            [TimeSpan.FromDays(1), TimeSpan.FromDays(2), TimeSpan.FromDays(3)],
            normal.Select(step => step.After));
        Assert.Equal(
            [TimeSpan.FromDays(3), TimeSpan.FromDays(5), TimeSpan.FromDays(10)],
            low.Select(step => step.After));
        Assert.Equal([RegistryDefaults.CuratorRole], critical[0].Recipients);
        Assert.Equal([RegistryDefaults.CuratorRole, RegistryDefaults.ApproverRole], critical[1].Recipients);
        Assert.Equal([RegistryDefaults.CuratorRole, RegistryDefaults.ApproverRole], critical[2].Recipients);
    }
}
