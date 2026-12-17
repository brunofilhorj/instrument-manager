using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Query.Api.Instruments;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Critério 2.3 da Fase 1, primeiro item: quem lê <c>im.instrument.state.v1</c> do início reconstrói o mesmo conjunto
/// que a Query API devolve, e instrumento Pending não aparece.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class InstrumentStateTopicTests(PostgresFixture postgres, KafkaFixture kafka) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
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

        var rebuilt = await RebuildFromStateTopicAsync();
        var published = await PublishedViewsAsync();

        Assert.NotEmpty(published);
        Assert.DoesNotContain(pendingId.ToString(), rebuilt.Keys);
        Assert.Equal(published.Keys.Order(), rebuilt.Keys.Order());
        foreach (var (instrumentId, view) in published)
            Assert.Equal(Snapshot.Of(view), Snapshot.Of(rebuilt[instrumentId]));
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

    /// <summary>
    /// Lê o tópico como um consumidor novo: a última mensagem de cada chave é o estado do instrumento,
    /// que é o que a compactação preserva.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, InstrumentState>> RebuildFromStateTopicAsync()
    {
        var (count, keys) = await StateMessagesInOutboxAsync();
        var serializer = new AvroEventSerializer<object>(kafka.CreateSchemaRegistryClient());
        var latest = new Dictionary<string, InstrumentState>(StringComparer.Ordinal);
        foreach (var message in kafka.ReadFromStart(Topics.InstrumentState, count, Timeout, keys))
        {
            var envelope = await serializer.DeserializeAsync(message.Message.Value, Topics.InstrumentState);
            latest[message.Message.Key] = Assert.IsType<InstrumentState>(envelope.Data);
        }

        return latest;
    }

    private async Task<(int Count, IReadOnlySet<string> Keys)> StateMessagesInOutboxAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT subject FROM outbox WHERE type = @type", connection);
        command.Parameters.AddWithValue("type", EventTypes.InstrumentState);

        var subjects = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            subjects.Add(reader.GetString(0));

        return (subjects.Count, subjects.ToHashSet(StringComparer.Ordinal));
    }

    private async Task<IReadOnlyDictionary<string, InstrumentView>> PublishedViewsAsync()
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        var store = new InstrumentReadStore(dataSource);
        var views = new Dictionary<string, InstrumentView>(StringComparer.Ordinal);
        foreach (var instrumentId in await ProjectedInstrumentsAsync(dataSource))
        {
            var view = await store.FindByIdAsync(instrumentId, asOf: null, CancellationToken.None);
            if (view is { IsPending: false })
                views[instrumentId.ToString()] = view;
        }

        return views;
    }

    private static async Task<IReadOnlyList<Guid>> ProjectedInstrumentsAsync(NpgsqlDataSource dataSource)
    {
        await using var command = dataSource.CreateCommand("SELECT instrument_id FROM instrument_read");
        var instrumentIds = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            instrumentIds.Add(reader.GetGuid(0));

        return instrumentIds;
    }

    /// <summary>
    /// O que precisa coincidir entre o state e a Query API, num formato comparável por valor.
    /// </summary>
    private sealed record Snapshot(string Json)
    {
        public static Snapshot Of(InstrumentView view) =>
            From(
                view.Kind,
                view.Status,
                view.Version,
                view.IsPending,
                view.HeldFields,
                view.Fields,
                view.Aliases.Select(alias => (alias.IdType, alias.IdValue, alias.SourceSystem)));

        public static Snapshot Of(InstrumentState state) =>
            From(
                state.Kind,
                state.Status,
                state.Version,
                state.IsPending,
                state.HeldFields,
                state.Fields.ToDictionary(field => field.Path, field => field.Value),
                state.Aliases.Select(alias => (alias.IdType, alias.IdValue, alias.SourceSystem)));

        private static Snapshot From(
            string kind,
            string status,
            long version,
            bool isPending,
            IReadOnlyList<string> heldFields,
            IReadOnlyDictionary<string, JsonElement> fields,
            IEnumerable<(string IdType, string IdValue, string SourceSystem)> aliases) =>
            new(JsonSerializer.Serialize(new
            {
                kind,
                status,
                version,
                isPending,
                heldFields,
                fields = new SortedDictionary<string, JsonElement>(fields.ToDictionary(), StringComparer.Ordinal),
                aliases = aliases.Order().Select(alias => $"{alias.IdType}:{alias.IdValue}:{alias.SourceSystem}"),
            }));
    }
}
