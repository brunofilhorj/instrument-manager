using InstrumentManager.Domain;

namespace InstrumentManager.Domain.Tests;

public class TradingLineTests
{
    private static readonly TradingLine Old = new("219", new DateOnly(2026, 5, 15), new DateOnly(2026, 5, 11));

    [Fact]
    public void Last_reported_line_replaces_the_older_one_and_not_the_other_way_around()
    {
        var current = new TradingLine("220", new DateOnly(2026, 12, 23), new DateOnly(2026, 5, 18));

        Assert.True(current.CanReplace(Old));
        Assert.False(Old.CanReplace(current));
    }

    [Fact]
    public void Line_that_has_not_started_trading_waits_even_when_reported_later()
    {
        var future = new TradingLine("220", new DateOnly(2026, 5, 16), new DateOnly(2026, 5, 18));
        var started = new TradingLine("220", new DateOnly(2026, 5, 18), new DateOnly(2026, 5, 18));

        Assert.False(future.CanReplace(Old));
        Assert.True(started.CanReplace(Old));
    }

    [Fact]
    public void Same_report_date_falls_back_to_the_last_to_start()
    {
        var later = new TradingLine("100", Old.ReportedOn, new DateOnly(2026, 5, 14));

        Assert.True(later.CanReplace(Old));
        Assert.False(Old.CanReplace(later));
    }

    [Fact]
    public void Line_without_a_report_date_never_replaces_a_known_one()
    {
        var unknown = new TradingLine("999", null, null);

        Assert.False(unknown.CanReplace(Old));
        Assert.True(Old.CanReplace(unknown));
    }

    [Fact]
    public void Same_line_is_always_accepted()
    {
        var earlierReport = new TradingLine(Old.Id, new DateOnly(2026, 5, 12), Old.TradingStart);

        Assert.True(earlierReport.CanReplace(Old));
        Assert.False(earlierReport.IsNewerThan(Old));
    }

    [Fact]
    public void Tie_does_not_depend_on_the_order()
    {
        var twin = new TradingLine("218", Old.ReportedOn, Old.TradingStart);

        Assert.True(Old.CanReplace(twin));
        Assert.False(twin.CanReplace(Old));
    }
}
