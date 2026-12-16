using InstrumentManager.Contracts;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class OutboxDispatchTests(PostgresFixture postgres) : IAsyncLifetime
{
    private string _connectionString = string.Empty;

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Drain_publishes_each_event_id_once_and_marks_the_outbox()
    {
        await IdentitySchema.ApplyAsync(_connectionString);
        await MasterSchema.ApplyAsync(_connectionString);
        var eventId = "evt-" + Guid.CreateVersion7().ToString("n");
        var occurredAt = new DateTimeOffset(2026, 12, 12, 16, 0, 0, TimeSpan.Zero);
        await InsertAsync(eventId, occurredAt);

        var published = new List<OutboxMessage>();
        var dispatcher = new OutboxDispatcher(
            NpgsqlDataSource.Create(_connectionString),
            new RecordingPublisher(published),
            new FixedTime(occurredAt.AddMinutes(1)));

        var first = await dispatcher.DrainAsync(CancellationToken.None);
        var second = await dispatcher.DrainAsync(CancellationToken.None);

        Assert.Equal(1, first);
        Assert.Equal(0, second);
        var message = Assert.Single(published);
        Assert.Equal(eventId, message.EventId);
        Assert.Equal(EventTypes.InstrumentCreated, message.Type);
        Assert.Equal(Topics.InstrumentEvents, message.Topic);
        await using var connection = await OpenAsync();
        Assert.Equal(occurredAt.AddMinutes(1), await PublishedAtAsync(connection, eventId));
    }

    [Fact]
    public async Task Logging_publisher_accepts_the_envelope_and_kafka_stays_unsupported()
    {
        var message = new OutboxMessage(
            "evt-log",
            EventTypes.DqConflictDetected,
            1,
            Guid.CreateVersion7().ToString(),
            new DateTimeOffset(2026, 12, 12, 16, 0, 0, TimeSpan.Zero),
            "batch-1",
            null,
            Topics.Dq,
            Parse("{}"));

        await new LoggingOutboxPublisher(Microsoft.Extensions.Logging.Abstractions.NullLogger<LoggingOutboxPublisher>.Instance)
            .PublishAsync(message, CancellationToken.None);

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            new KafkaOutboxPublisher().PublishAsync(message, CancellationToken.None));
    }

    private static System.Text.Json.JsonElement Parse(string json)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private async Task InsertAsync(string eventId, DateTimeOffset occurredAt)
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO outbox (
                event_id, type, schema_version, subject, occurred_at, correlation_id, payload)
            VALUES (
                @event_id, @type, 1, @subject, @occurred_at, 'batch-1', '{}'::jsonb)
            """,
            connection);
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.AddWithValue("type", EventTypes.InstrumentCreated);
        command.Parameters.AddWithValue("subject", Guid.CreateVersion7().ToString());
        command.Parameters.AddWithValue("occurred_at", occurredAt);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<DateTimeOffset> PublishedAtAsync(NpgsqlConnection connection, string eventId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT published_at FROM outbox WHERE event_id = @event_id",
            connection);
        command.Parameters.AddWithValue("event_id", eventId);
        var scalar = await command.ExecuteScalarAsync();
        return scalar switch
        {
            DateTimeOffset published => published,
            DateTime published => new DateTimeOffset(DateTime.SpecifyKind(published, DateTimeKind.Utc)),
            _ => throw new InvalidOperationException("published_at ausente."),
        };
    }

    private sealed class RecordingPublisher(List<OutboxMessage> published) : IOutboxPublisher
    {
        public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
        {
            published.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
