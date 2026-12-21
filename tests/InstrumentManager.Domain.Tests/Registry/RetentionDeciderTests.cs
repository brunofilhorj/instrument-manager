using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public class RetentionDeciderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly SourceRetention Policy = new("inoa", batchWithCadastralChangeDays: 10, batchWithoutCadastralChangeDays: 1);

    [Fact]
    public void Expired_batch_without_cadastral_change_is_deleted()
    {
        var batch = new LandingBatchRetention(Now.AddDays(-2), CadastralChange: false, IsLatestOfKey: false, ReferencedByCurrentClaim: false);

        Assert.False(RetentionDecider.Keep(batch, Policy, Now));
    }

    [Fact]
    public void Expired_batch_with_cadastral_change_stays_inside_the_longer_deadline()
    {
        var batch = new LandingBatchRetention(Now.AddDays(-2), CadastralChange: true, IsLatestOfKey: false, ReferencedByCurrentClaim: false);

        Assert.True(RetentionDecider.Keep(batch, Policy, Now));
    }

    [Fact]
    public void Null_cadastral_flag_is_treated_as_change()
    {
        var batch = new LandingBatchRetention(Now.AddDays(-2), CadastralChange: null, IsLatestOfKey: false, ReferencedByCurrentClaim: false);

        Assert.True(RetentionDecider.Keep(batch, Policy, Now));
    }

    [Fact]
    public void Latest_of_the_key_and_current_claim_are_kept_even_when_expired()
    {
        var latest = new LandingBatchRetention(Now.AddDays(-40), CadastralChange: false, IsLatestOfKey: true, ReferencedByCurrentClaim: false);
        var referenced = new LandingBatchRetention(Now.AddDays(-40), CadastralChange: false, IsLatestOfKey: false, ReferencedByCurrentClaim: true);

        Assert.True(RetentionDecider.Keep(latest, Policy, Now));
        Assert.True(RetentionDecider.Keep(referenced, Policy, Now));
    }

    [Fact]
    public void Zero_days_keeps_everything()
    {
        var batch = new LandingBatchRetention(Now.AddDays(-400), CadastralChange: false, IsLatestOfKey: false, ReferencedByCurrentClaim: false);

        Assert.True(RetentionDecider.Keep(batch, SourceRetention.KeepAll("inoa"), Now));
    }
}
