using InstrumentManager.Contracts;
using InstrumentManager.Master.ReadModel;

namespace InstrumentManager.Integration.Tests;

public sealed class HeldFieldsTests
{
    [Fact]
    public void Next_WhenRoundHoldsAField_AddsIt()
    {
        var held = HeldFields.Next([], Outcomes(("equity.lotSize", ResolutionOutcome.Held)));

        Assert.Equal(["equity.lotSize"], held);
    }

    [Fact]
    public void Next_WhenLaterRoundSettlesAHeldField_RemovesIt()
    {
        var held = HeldFields.Next(["equity.lotSize"], Outcomes(("equity.lotSize", ResolutionOutcome.Resolved)));

        Assert.Empty(held);
    }

    [Fact]
    public void Next_WhenRoundDoesNotDecideAHeldField_KeepsIt()
    {
        var held = HeldFields.Next(["equity.lotSize"], Outcomes(("name", ResolutionOutcome.Corroborated)));

        Assert.Equal(["equity.lotSize"], held);
    }

    private static Dictionary<string, ResolutionOutcome> Outcomes(params (string Path, ResolutionOutcome Outcome)[] outcomes) =>
        outcomes.ToDictionary(item => item.Path, item => item.Outcome, StringComparer.Ordinal);
}
