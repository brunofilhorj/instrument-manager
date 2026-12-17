using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using InstrumentManager.Query.Api.Instruments;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Os dois lados que os testes do <c>instrument.state</c> comparam: o que o tópico reconstrói e o que a Query API devolve.
/// </summary>
internal static class InstrumentStateViews
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Lê o tópico como um consumidor novo: a última mensagem de cada chave é o estado do instrumento,
    /// que é o que a compactação preserva. Só as chaves deste banco contam, porque o tópico é do fixture inteiro.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, InstrumentState>> RebuildFromTopicAsync(
        string connectionString,
        KafkaFixture kafka)
    {
        var (count, keys) = await StateMessagesInOutboxAsync(connectionString);
        var serializer = new AvroEventSerializer<object>(kafka.CreateSchemaRegistryClient());
        var latest = new Dictionary<string, InstrumentState>(StringComparer.Ordinal);
        foreach (var message in kafka.ReadFromStart(Topics.InstrumentState, count, Timeout, keys))
        {
            var envelope = await serializer.DeserializeAsync(message.Message.Value, Topics.InstrumentState);
            latest[message.Message.Key] = Assert.IsType<InstrumentState>(envelope.Data);
        }

        return latest;
    }

    /// <summary>
    /// Visão vigente da Query API de cada instrumento publicado (não Pending).
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, InstrumentView>> PublishedViewsAsync(string connectionString)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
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

    private static async Task<(int Count, IReadOnlySet<string> Keys)> StateMessagesInOutboxAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT subject FROM outbox WHERE type = @type", connection);
        command.Parameters.AddWithValue("type", EventTypes.InstrumentState);

        var subjects = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            subjects.Add(reader.GetString(0));

        return (subjects.Count, subjects.ToHashSet(StringComparer.Ordinal));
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
}
