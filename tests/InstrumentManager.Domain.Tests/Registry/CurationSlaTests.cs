using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public class CurationSlaTests
{
    private static readonly EscalationStep Warning = new(EscalationStage.Warning, TimeSpan.FromHours(4), ["curator"]);
    private static readonly EscalationStep Owner = new(EscalationStage.Owner, TimeSpan.FromHours(8), ["approver"]);

    [Fact]
    public void StepsFor_RuleNamingTheKindWinsOverRuleForAllKinds()
    {
        var general = new CurationSlaRule(Criticality.Critical, [], [Warning, Owner]);
        var cdb = new CurationSlaRule(Criticality.Critical, [InstrumentKind.CDB], [Warning]);
        var sla = new CurationSla([general, cdb]);

        Assert.Equal(cdb.Steps, sla.StepsFor(Criticality.Critical, InstrumentKind.CDB));
        Assert.Equal(general.Steps, sla.StepsFor(Criticality.Critical, InstrumentKind.Equity));
    }

    [Fact]
    public void StepsFor_WithoutRuleForTheCriticality_ReturnsNoSteps()
    {
        var sla = new CurationSla([new CurationSlaRule(Criticality.Critical, [], [Warning])]);

        Assert.Empty(sla.StepsFor(Criticality.Normal, InstrumentKind.Equity));
    }

    [Fact]
    public void Rule_RejectsStepsOutOfOrder()
    {
        Assert.Throws<ArgumentException>(() => new CurationSlaRule(Criticality.Critical, [], [Owner, Warning]));
    }

    [Fact]
    public void Rule_RejectsLaterStageWithShorterDeadline()
    {
        var earlyOwner = new EscalationStep(EscalationStage.Owner, TimeSpan.FromHours(1), ["approver"]);

        Assert.Throws<ArgumentException>(() => new CurationSlaRule(Criticality.Critical, [], [Warning, earlyOwner]));
    }
}
