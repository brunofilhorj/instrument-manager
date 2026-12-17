using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Master;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Normalizer.Pipeline;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// T-09: <c>publish-state</c> preenche o tópico de state a partir do modelo de leitura, sem criar versão,
/// e rodar de novo não duplica <c>EventId</c> na outbox.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class PublishStateCommandTests(PostgresFixture postgres, KafkaFixture kafka) : IAsyncLifetime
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
    public void Help_says_the_command_does_not_create_a_version()
    {
        Assert.Contains("Não cria versão", PublishStateCommand.Help, StringComparison.Ordinal);
        Assert.Contains("Pending", PublishStateCommand.Help, StringComparison.Ordinal);
        Assert.Contains(Topics.InstrumentState, PublishStateCommand.Help, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publishing_state_over_an_empty_topic_rebuilds_every_published_instrument_without_a_new_version()
    {
        await _hosts.LandAsync("batch-equities", "inoa", "equities.json");
        await _hosts.LandAsync("batch-cdb", "inoa", "cdb-cdbr260086u.json");
        await _hosts.ApplyAsync();
        var pendingId = await CreatePendingInstrumentAsync();
        await DeleteStatesFromOutboxAsync();
        await _hosts.DispatchOutboxAsync();
        var versionsBefore = await ReadModelVersionsAsync();

        var result = await PublishStateAsync();
        await _hosts.DispatchOutboxAsync();

        var published = await InstrumentStateViews.PublishedViewsAsync(_connectionString);
        var rebuilt = await InstrumentStateViews.RebuildFromTopicAsync(_connectionString, kafka);
        Assert.NotEmpty(published);
        Assert.Equal(published.Count, result.Enqueued);
        Assert.DoesNotContain(pendingId.ToString(), rebuilt.Keys);
        Assert.Equal(published.Keys.Order(), rebuilt.Keys.Order());
        foreach (var (instrumentId, view) in published)
            Assert.Equal(StateSnapshot.Of(view), StateSnapshot.Of(rebuilt[instrumentId]));
        Assert.Equal(versionsBefore, await ReadModelVersionsAsync());
    }

    [Fact]
    public async Task Publishing_state_twice_does_not_duplicate_the_event_id()
    {
        await _hosts.LandAsync("batch-equities", "inoa", "equities.json");
        await _hosts.ApplyAsync();
        await DeleteStatesFromOutboxAsync();

        var first = await PublishStateAsync();
        var eventIds = await StateEventIdsAsync();
        var second = await PublishStateAsync();

        Assert.True(first.Enqueued > 0);
        Assert.Equal(first.Instruments, first.Enqueued);
        Assert.Equal(0, second.Enqueued);
        Assert.Equal(first.Enqueued, eventIds.Count);
        Assert.Equal(eventIds, await StateEventIdsAsync());
    }

    private async Task<StatePublishResult> PublishStateAsync()
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        return await PublishStateCommand.Create(dataSource).PublishAsync(CancellationToken.None);
    }

    private async Task<Guid> CreatePendingInstrumentAsync()
    {
        var master = new MasterTestBed(_connectionString);
        var instrumentId = await master.NewInstrumentAsync(InstrumentKind.Equity, "PEND4", (IdentifierType.TICKER, "PEND4"));
        await master.ApplyAsync(
            instrumentId,
            PendingObservedAt,
            ("identifiers.ISIN", "BRPENDACNOR3"),
            ("identifiers.ISIN", "BRPENDACNOR4"));
        return instrumentId;
    }

    /// <summary>
    /// Simula instrumentos publicados antes do <c>instrument.state</c> existir: a versão está lá, o state não.
    /// </summary>
    private async Task DeleteStatesFromOutboxAsync()
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await using var command = dataSource.CreateCommand("DELETE FROM outbox WHERE type = @type");
        command.Parameters.AddWithValue("type", EventTypes.InstrumentState);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<IReadOnlyDictionary<Guid, long>> ReadModelVersionsAsync()
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await using var command = dataSource.CreateCommand("SELECT instrument_id, version FROM instrument_read");
        var versions = new Dictionary<Guid, long>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            versions[reader.GetGuid(0)] = reader.GetInt64(1);

        return versions;
    }

    private async Task<IReadOnlyList<string>> StateEventIdsAsync()
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await using var command = dataSource.CreateCommand(
            "SELECT event_id FROM outbox WHERE type = @type ORDER BY event_id");
        command.Parameters.AddWithValue("type", EventTypes.InstrumentState);
        var eventIds = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            eventIds.Add(reader.GetString(0));

        return eventIds;
    }
}
