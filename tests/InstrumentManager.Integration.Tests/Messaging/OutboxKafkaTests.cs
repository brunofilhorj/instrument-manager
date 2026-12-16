using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer.Pipeline;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Critério 1.7 da Fase 1, primeiro item: o sample do CDB vira <c>instrument.created</c> no Kafka,
/// legível pelo schema registrado.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class OutboxKafkaTests(PostgresFixture postgres, KafkaFixture kafka) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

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
    public async Task Cdb_batch_publishes_instrument_created_readable_with_the_registered_schema()
    {
        await _hosts.LandAsync("batch-cdb", "inoa", "cdb-cdbr260086u.json");

        await _hosts.RunAsync();

        var (eventId, instrumentId) = await CreatedInOutboxAsync();
        var message = Assert.Single(kafka.ReadFromStart(Topics.InstrumentEvents, 1, Timeout, key: instrumentId));
        var envelope = await new AvroEventSerializer<object>(kafka.CreateSchemaRegistryClient())
            .DeserializeAsync(message.Message.Value, Topics.InstrumentEvents);
        Assert.Equal(eventId, envelope.EventId);
        Assert.Equal(EventTypes.InstrumentCreated, envelope.Type);
        Assert.Equal("batch-cdb", envelope.CorrelationId);
        var created = Assert.IsType<InstrumentCreated>(envelope.Data);
        Assert.Equal(instrumentId, created.InstrumentId);
        Assert.Equal("CDB", created.Register.GetProperty("kind").GetString());
        Assert.Equal(0, await UnpublishedAsync());
    }

    private async Task<(string EventId, string InstrumentId)> CreatedInOutboxAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT event_id, subject FROM outbox WHERE type = @type",
            connection);
        command.Parameters.AddWithValue("type", EventTypes.InstrumentCreated);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetString(1));
    }

    private async Task<long> UnpublishedAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM outbox WHERE published_at IS NULL", connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
