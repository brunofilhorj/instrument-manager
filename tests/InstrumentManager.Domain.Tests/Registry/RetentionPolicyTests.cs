using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public class RetentionPolicyTests
{
    [Fact]
    public void ForSource_ReturnsTheConfiguredRetention()
    {
        var nelogica = new SourceRetention("nelogica", batchWithCadastralChangeDays: 365, batchWithoutCadastralChangeDays: 7);
        var policy = new RetentionPolicy([nelogica], candidateInboxDays: 7, outboxDays: 30);

        Assert.Equal(nelogica, policy.ForSource("nelogica"));
    }

    [Fact]
    public void ForSource_WithoutConfiguration_KeepsAllBatches()
    {
        var policy = new RetentionPolicy([], candidateInboxDays: 7, outboxDays: 0);

        var retention = policy.ForSource("inoa");

        Assert.Equal(0, retention.BatchWithCadastralChangeDays);
        Assert.Equal(0, retention.BatchWithoutCadastralChangeDays);
    }

    [Fact]
    public void RejectsRepeatedSource()
    {
        var retention = SourceRetention.KeepAll("inoa");

        Assert.Throws<ArgumentException>(() => new RetentionPolicy([retention, retention], 7, 0));
    }

    [Fact]
    public void RejectsNegativeDays()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RetentionPolicy([], candidateInboxDays: -1, outboxDays: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SourceRetention("inoa", -1, 0));
    }
}
