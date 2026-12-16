using InstrumentManager.Master.Pipeline;
using Microsoft.Extensions.Configuration;

namespace InstrumentManager.Integration.Tests;

public sealed class CandidateInboxRetentionTests
{
    [Fact]
    public void From_WithoutConfiguration_UsesTheSafeDefault()
    {
        var retention = CandidateInboxRetention.From(Configuration(null));

        Assert.Equal(CandidateInboxRetention.DefaultDays, retention.Days);
        Assert.True(retention.IsEnabled);
    }

    [Fact]
    public void From_Zero_DisablesThePurge()
    {
        Assert.False(CandidateInboxRetention.From(Configuration("0")).IsEnabled);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("sete")]
    public void From_InvalidValue_FailsFast(string configured)
    {
        Assert.Throws<InvalidOperationException>(() => CandidateInboxRetention.From(Configuration(configured)));
    }

    private static IConfiguration Configuration(string? retentionDays) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CandidateInboxRetention.ConfigurationKey] = retentionDays,
            })
            .Build();
}
