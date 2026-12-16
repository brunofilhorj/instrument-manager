using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Master;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer.Pipeline;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Critério 1.7 da Fase 1 (DLQ): o candidate envenenado vai para a DLQ sem travar os seguintes,
/// e o <c>dlq replay</c> aplica a mensagem depois que a causa é corrigida.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class DeadLetterReplayTests(PostgresFixture postgres, KafkaFixture kafka)
{
    private const string LateTicker = "LATE3";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Poisoned_candidate_goes_to_the_dlq_without_blocking_and_replay_applies_it_after_the_fix()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        await using var hosts = new PipelineHosts(connectionString, kafka.Options, CandidateTransport.Kafka);
        await hosts.InitializeAsync();
        var lateInstrument = Guid.CreateVersion7();
        var poisoned = LateCandidate(lateInstrument);

        await ProduceAsync(poisoned);
        await hosts.LandAsync("batch-cdb", "inoa", "cdb-cdbr260086u.json");
        await hosts.RunAsync();

        var dead = Assert.Single(kafka.ReadFromStart(DeadLetterTopic.For(Topics.InstrumentCandidate), 1, Timeout, key: poisoned.Subject));
        Assert.Contains("não existe", dead.Message.Headers.GetString(MessageHeaders.DeadLetterReason));
        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM outbox WHERE type = 'instrument.created'"));
        Assert.True(Backlog().Pending >= 1);

        await InsertInstrumentAsync(connectionString, lateInstrument);
        var exitCode = await DeadLetterCommand.ExecuteAsync(["replay", Topics.InstrumentCandidate], CommandConfiguration(), CancellationToken.None);
        await hosts.RunAsync();

        Assert.Equal(0, exitCode);
        Assert.Equal(0, Backlog().Pending);
        Assert.True(await CountAsync(connectionString, "SELECT count(*) FROM claim WHERE instrument_id = @value", lateInstrument) > 0);
        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM candidate_inbox WHERE event_id = @value", poisoned.EventId));
    }

    private DeadLetterBacklogSnapshot Backlog() =>
        new DeadLetterBacklog(kafka.Options, TimeProvider.System).Measure(Topics.InstrumentCandidate);

    private IConfiguration CommandConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Master:Kafka:BootstrapServers"] = kafka.Options.BootstrapServers,
            })
            .Build();

    private async Task ProduceAsync(EventEnvelope<InstrumentCandidate> candidate)
    {
        using var producer = MessagingServiceCollectionExtensions.BuildProducer(kafka.Options);
        var serializer = new AvroEventSerializer<InstrumentCandidate>(kafka.CreateSchemaRegistryClient());
        await new KafkaEventProducer<InstrumentCandidate>(producer, serializer)
            .ProduceAsync(Topics.InstrumentCandidate, candidate.Subject, candidate, CancellationToken.None);
    }

    /// <summary>
    /// Candidate de um instrumento que o Master ainda não conhece: a aplicação falha até o instrumento existir.
    /// </summary>
    private static EventEnvelope<InstrumentCandidate> LateCandidate(Guid instrumentId)
    {
        var observedAt = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        using var name = JsonDocument.Parse("\"Late Corp\"");
        return new EventEnvelope<InstrumentCandidate>(
            "evt-late-" + instrumentId.ToString("n"),
            EventTypes.InstrumentCandidate,
            1,
            $"TICKER:{LateTicker}",
            observedAt,
            "batch-late",
            null,
            new InstrumentCandidate(
                instrumentId.ToString(),
                "inoa",
                observedAt,
                1,
                [new CandidateClaim("name", name.RootElement.Clone(), null, null)],
                [new CandidateIdentifier("TICKER", LateTicker, "inoa")]));
    }

    private static async Task InsertInstrumentAsync(string connectionString, Guid instrumentId)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO instrument (instrument_id, kind, subtype, status, name, currency)
            VALUES (@instrument_id, 'Equity', NULL, 'Active', 'Late Corp', 'BRL')
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(string connectionString, string sql, object? value = null)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        if (value is not null)
            command.Parameters.AddWithValue("value", value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
