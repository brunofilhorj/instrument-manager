using InstrumentManager.Domain;
using InstrumentManager.Normalizer.Pipeline;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Critério 2.3 da Fase 1, primeiro item: quem lê <c>im.instrument.state.v1</c> do início reconstrói o mesmo conjunto
/// que a Query API devolve, e instrumento Pending não aparece.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class InstrumentStateTopicTests(PostgresFixture postgres, KafkaFixture kafka) : IAsyncLifetime
{
    private static readonly DateTimeOffset PendingObservedAt = new(2026, 12, 16, 16, 0, 0, TimeSpan.Zero);

    private string _connectionString = string.Empty;
    private PipelineHosts _hosts = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _hosts = new PipelineHosts(_connectionString, kafka.Options, CandidateTransport.Inbox);
        await _hosts.InitializeAsync();
    }

    public async Task DisposeAsync() => await _hosts.DisposeAsync();

    [Fact]
    public async Task Reading_the_state_topic_from_the_start_rebuilds_what_the_query_api_returns()
    {
        await _hosts.LandAsync("batch-equities", "inoa", "equities.json");
        await _hosts.LandAsync("batch-cdb", "inoa", "cdb-cdbr260086u.json");
        await _hosts.RunAsync();
        var pendingId = await CreatePendingInstrumentAsync();
        await _hosts.RunAsync();

        var rebuilt = await InstrumentStateViews.RebuildFromTopicAsync(_connectionString, kafka);
        var published = await InstrumentStateViews.PublishedViewsAsync(_connectionString);

        Assert.NotEmpty(published);
        Assert.DoesNotContain(pendingId.ToString(), rebuilt.Keys);
        Assert.Equal(published.Keys.Order(), rebuilt.Keys.Order());
        foreach (var (instrumentId, view) in published)
            Assert.Equal(StateSnapshot.Of(view), StateSnapshot.Of(rebuilt[instrumentId]));
    }

    private async Task<Guid> CreatePendingInstrumentAsync()
    {
        var master = new MasterTestBed(_connectionString);
        var instrumentId = await master.NewInstrumentAsync(InstrumentKind.Equity, "PEND3", (IdentifierType.TICKER, "PEND3"));
        await master.ApplyAsync(
            instrumentId,
            PendingObservedAt,
            ("identifiers.ISIN", "BRPENDACNOR1"),
            ("identifiers.ISIN", "BRPENDACNOR2"));
        return instrumentId;
    }
}
