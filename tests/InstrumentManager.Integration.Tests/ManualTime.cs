namespace InstrumentManager.Integration.Tests;

/// <summary>A clock the test moves by hand.</summary>
public sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    // PostgreSQL keeps microseconds: without truncating, comparing "exactly on time" would fail by rounding.
    private DateTimeOffset _now = new(start.Ticks - start.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
