using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public class SlaEvaluatorTests
{
    // Monday 2026-12-14 10:00 UTC. Friday before is 2026-12-11.
    private static readonly DateTimeOffset MondayMorning = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FridayMorning = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Critical_issue_reaches_warning_owner_and_alert_on_the_default_deadlines()
    {
        var sla = RegistryDefaults.CurationSla;
        var opened = MondayMorning;

        Assert.Null(Stage(opened, opened.AddHours(2).AddTicks(-1), sla, Criticality.Critical));
        Assert.Equal(EscalationStage.Warning, Stage(opened, opened.AddHours(2), sla, Criticality.Critical));
        Assert.Equal(EscalationStage.Owner, Stage(opened, opened.AddHours(4), sla, Criticality.Critical));
        Assert.Equal(EscalationStage.Alert, Stage(opened, opened.AddDays(1), sla, Criticality.Critical));
    }

    [Fact]
    public void Normal_deadlines_skip_the_weekend()
    {
        var sla = RegistryDefaults.CurationSla;
        var opened = FridayMorning;

        Assert.Null(Stage(opened, FridayMorning.AddDays(1), sla, Criticality.Normal));
        Assert.Equal(EscalationStage.Warning, Stage(opened, MondayMorning, sla, Criticality.Normal));
        Assert.Equal(EscalationStage.Owner, Stage(opened, MondayMorning.AddDays(1), sla, Criticality.Normal));
        Assert.Equal(EscalationStage.Alert, Stage(opened, MondayMorning.AddDays(2), sla, Criticality.Normal));
    }

    [Fact]
    public void Late_job_returns_every_stage_not_yet_recorded()
    {
        var due = SlaEvaluator.NewlyReached(
            MondayMorning,
            MondayMorning.AddDays(1),
            RegistryDefaults.CurationSla,
            Criticality.Critical,
            InstrumentKind.Equity,
            alreadyReached: null);

        Assert.Equal(
            [EscalationStage.Warning, EscalationStage.Owner, EscalationStage.Alert],
            due.Select(step => step.Stage));
    }

    [Fact]
    public void Already_recorded_stage_is_not_returned_again()
    {
        var due = SlaEvaluator.NewlyReached(
            MondayMorning,
            MondayMorning.AddHours(4),
            RegistryDefaults.CurationSla,
            Criticality.Critical,
            InstrumentKind.CDB,
            EscalationStage.Warning);

        Assert.Equal([EscalationStage.Owner], due.Select(step => step.Stage));
    }

    [Fact]
    public void Issue_without_criticality_or_kind_does_not_escalate()
    {
        Assert.Empty(SlaEvaluator.NewlyReached(
            MondayMorning,
            MondayMorning.AddDays(10),
            RegistryDefaults.CurationSla,
            criticality: null,
            InstrumentKind.Equity,
            alreadyReached: null));
    }

    [Fact]
    public void Without_a_class_only_the_rules_for_every_class_count()
    {
        EscalationStep[] steps = [new(EscalationStage.Warning, TimeSpan.FromHours(1), ["curator"])];
        var sla = new CurationSla(
        [
            new CurationSlaRule(Criticality.Critical, [], steps),
            new CurationSlaRule(Criticality.Low, [InstrumentKind.Equity], steps),
        ]);

        Assert.Single(Reached(Criticality.Critical));
        Assert.Empty(Reached(Criticality.Low));

        IReadOnlyList<EscalationStep> Reached(Criticality criticality) => SlaEvaluator.NewlyReached(
            MondayMorning, MondayMorning.AddDays(1), sla, criticality, kind: null, alreadyReached: null);
    }

    [Fact]
    public void Freshness_counts_only_business_hours()
    {
        var sla = RegistryDefaults.InoaFreshnessSla;
        var fridayEvening = new DateTimeOffset(2026, 12, 11, 18, 0, 0, TimeSpan.Zero);

        Assert.False(SourceFreshness.IsOverdue(fridayEvening, sla, fridayEvening.AddHours(26)));
        Assert.False(SourceFreshness.IsOverdue(fridayEvening, sla, new DateTimeOffset(2026, 12, 14, 19, 0, 0, TimeSpan.Zero)));
        Assert.True(SourceFreshness.IsOverdue(fridayEvening, sla, new DateTimeOffset(2026, 12, 14, 20, 0, 0, TimeSpan.Zero).AddTicks(1)));
        Assert.True(SourceFreshness.IsOverdue(lastBatchAt: null, sla, MondayMorning));
        Assert.False(SourceFreshness.IsOverdue(fridayEvening, freshnessSla: null, MondayMorning.AddDays(10)));
    }

    private static EscalationStage? Stage(
        DateTimeOffset openedAt,
        DateTimeOffset asOf,
        CurationSla sla,
        Criticality criticality) =>
        SlaEvaluator.StageReached(openedAt, asOf, sla, criticality, InstrumentKind.Equity);
}
