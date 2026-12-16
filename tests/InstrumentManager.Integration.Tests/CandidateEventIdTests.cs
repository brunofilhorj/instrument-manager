using InstrumentManager.Normalizer.Pipeline;

namespace InstrumentManager.Integration.Tests;

public sealed class CandidateEventIdTests
{
    [Fact]
    public void For_MatchesTheRfc9562UuidV5OfBatchAndSubject()
    {
        // Referência gerada com uuid.uuid5 do Python, com o mesmo namespace e o nome "batch-cdb\nCETIP_CODE:CDBR260086U".
        Assert.Equal("72eca0a0-148e-5d0a-acc6-76de213fa323", CandidateEventId.For("batch-cdb", "CETIP_CODE:CDBR260086U"));
    }

    [Fact]
    public void For_IsStableForTheSameBatchAndSubject()
    {
        Assert.Equal(CandidateEventId.For("batch-1", "TICKER:ENBR3F"), CandidateEventId.For("batch-1", "TICKER:ENBR3F"));
    }

    [Theory]
    [InlineData("batch-2", "TICKER:ENBR3F")]
    [InlineData("batch-1", "TICKER:ENBR3")]
    public void For_ChangesWhenBatchOrSubjectChanges(string batchId, string subject)
    {
        Assert.NotEqual(CandidateEventId.For("batch-1", "TICKER:ENBR3F"), CandidateEventId.For(batchId, subject));
    }

    [Theory]
    [InlineData("", "TICKER:ENBR3F")]
    [InlineData("batch-1", " ")]
    public void For_RejectsBlankValues(string batchId, string subject)
    {
        Assert.Throws<ArgumentException>(() => CandidateEventId.For(batchId, subject));
    }
}
