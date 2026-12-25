namespace InstrumentManager.Domain.Tests;

public class SelicCodeTests
{
    private static readonly DateOnly Maturity = new(2026, 12, 1);

    [Fact]
    public void Each_maturity_of_the_same_code_has_its_own_value()
    {
        Assert.Equal("760199@20261201", SelicCode.Compose(" 760199 ", Maturity));
        Assert.Equal("760199@20261203", SelicCode.Compose("760199", Maturity.AddDays(2)));
    }

    [Fact]
    public void Missing_part_gives_no_value()
    {
        Assert.Null(SelicCode.Compose(null, Maturity));
        Assert.Null(SelicCode.Compose(" ", Maturity));
        Assert.Null(SelicCode.Compose("760199", null));
    }
}
