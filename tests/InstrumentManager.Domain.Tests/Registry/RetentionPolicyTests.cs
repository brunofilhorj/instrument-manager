using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public class RetentionPolicyTests
{
    [Fact]
    public void ForSource_ReturnsTheConfiguredRetention()
    {
        var nelogica = new SourceRetention("nelogica", batchWithCadastralChangeDays: 365, batchWithoutCadastralChangeDays: 7);
        var policy = new RetentionPolicy([nelogica], DefaultRetention.KeepAll, candidateInboxDays: 7, outboxDays: 30);

        Assert.Equal(nelogica, policy.ForSource("nelogica"));
    }

    [Fact]
    public void ForSource_WithoutItsOwnEntry_UsesTheDefault()
    {
        var policy = new RetentionPolicy([], new DefaultRetention(365, 7), candidateInboxDays: 7, outboxDays: 0);

        Assert.Equal(new SourceRetention("nova", 365, 7), policy.ForSource("nova"));
    }

    [Fact]
    public void RequiresTheDefault() =>
        Assert.Throws<ArgumentNullException>(() => new RetentionPolicy([], null!, candidateInboxDays: 7, outboxDays: 0));

    [Fact]
    public void RejectsRepeatedSource()
    {
        var retention = SourceRetention.KeepAll("inoa");

        Assert.Throws<ArgumentException>(() => new RetentionPolicy([retention, retention], DefaultRetention.KeepAll, 7, 0));
    }

    [Fact]
    public void RejectsNegativeDays()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RetentionPolicy([], DefaultRetention.KeepAll, candidateInboxDays: -1, outboxDays: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SourceRetention("inoa", -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DefaultRetention(0, -1));
    }
}
