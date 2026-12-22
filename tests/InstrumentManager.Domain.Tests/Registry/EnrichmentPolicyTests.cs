using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public sealed class EnrichmentPolicyTests
{
    private static readonly EnrichmentRule General = new([], [], ApprovalMode.Manual);
    private static readonly EnrichmentRule ByKind = new([], [InstrumentKind.Equity], ApprovalMode.ManualOnException);
    private static readonly EnrichmentRule BySource = new(["parceiro"], [], ApprovalMode.Automatic, ApprovalMode.Manual);
    private static readonly EnrichmentRule ByBoth = new(["parceiro"], [InstrumentKind.Equity], ApprovalMode.Manual, ApprovalMode.ManualOnException);

    [Fact]
    public void Source_and_class_wins_then_source_then_class_then_general()
    {
        Assert.Equal(ApprovalMode.Manual, Upsert([General, ByKind, BySource, ByBoth], "parceiro", InstrumentKind.Equity));
        Assert.Equal(ApprovalMode.Automatic, Upsert([General, ByKind, BySource], "PARCEIRO", InstrumentKind.Equity));
        Assert.Equal(ApprovalMode.ManualOnException, Upsert([General, ByKind, BySource], "outra", InstrumentKind.Equity));
        Assert.Equal(ApprovalMode.Manual, Upsert([General, ByKind, BySource], "outra", InstrumentKind.CDB));
    }

    [Fact]
    public void Close_uses_its_own_approval_of_the_same_rule()
    {
        Assert.Equal(ApprovalMode.ManualOnException, Close([General, ByBoth], "parceiro", InstrumentKind.Equity));
        Assert.Equal(ApprovalMode.Automatic, Close([General, ByBoth], "outra", InstrumentKind.Equity));
    }

    [Fact]
    public void A_tie_goes_to_the_most_restrictive()
    {
        EnrichmentRule[] rules =
        [
            new(["parceiro"], [], ApprovalMode.Automatic, ApprovalMode.Manual),
            new(["parceiro"], [], ApprovalMode.ManualOnException, ApprovalMode.Automatic),
        ];

        Assert.Equal(ApprovalMode.ManualOnException, Upsert(rules, "parceiro", InstrumentKind.FII));
        Assert.Equal(ApprovalMode.Manual, Close(rules, "parceiro", InstrumentKind.FII));
    }

    [Fact]
    public void Several_classes_take_the_most_restrictive_decision()
    {
        EnrichmentRule[] rules = [new([], [InstrumentKind.Equity], ApprovalMode.Automatic), new([], [InstrumentKind.FII], ApprovalMode.ManualOnException)];

        Assert.Equal(ApprovalMode.ManualOnException, Upsert(rules, "x", InstrumentKind.Equity, InstrumentKind.FII));
        Assert.Equal(ApprovalMode.Manual, Upsert(rules, "x", InstrumentKind.Equity, InstrumentKind.CDB));
    }

    [Fact]
    public void An_item_without_instruments_ignores_rules_of_a_class()
    {
        Assert.Equal(ApprovalMode.Automatic, Upsert([BySource, ByBoth], "parceiro"));
        Assert.Equal(ApprovalMode.Manual, Upsert([ByKind], "parceiro"));
    }

    [Fact]
    public void Without_a_rule_an_upsert_is_manual_and_a_close_is_automatic()
    {
        Assert.Equal(ApprovalMode.Manual, Upsert([], "x", InstrumentKind.Equity));
        Assert.Equal(ApprovalMode.Automatic, Close([], "x", InstrumentKind.Equity));
        Assert.Equal(ApprovalMode.Manual, EnrichmentPolicy.WithoutRule(EnrichmentOperation.Upsert));
        Assert.Equal(ApprovalMode.Automatic, EnrichmentPolicy.WithoutRule(EnrichmentOperation.Close));
    }

    private static ApprovalMode Upsert(EnrichmentRule[] rules, string source, params InstrumentKind[] kinds) =>
        new EnrichmentPolicy("analysis", rules).ApprovalFor(source, kinds, EnrichmentOperation.Upsert);

    private static ApprovalMode Close(EnrichmentRule[] rules, string source, params InstrumentKind[] kinds) =>
        new EnrichmentPolicy("analysis", rules).ApprovalFor(source, kinds, EnrichmentOperation.Close);
}
