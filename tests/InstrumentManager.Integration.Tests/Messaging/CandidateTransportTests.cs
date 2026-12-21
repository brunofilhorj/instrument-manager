using System.Net;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer.Pipeline;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// O mesmo pipeline do CDB com o candidate pela <c>candidate_inbox</c> e pelo Kafka (design da Fase 1, decisão 2).
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class CandidateTransportTests(PostgresFixture postgres, KafkaFixture kafka)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(CandidateTransport.Inbox)]
    [InlineData(CandidateTransport.Kafka)]
    public async Task Cdb_reaches_the_query_api_and_the_events_topic(CandidateTransport transport)
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        await using var hosts = new PipelineHosts(connectionString, kafka.Options, transport);
        await hosts.InitializeAsync();
        await hosts.LandAsync("batch-cdb", "inoa", "cdb-cdbr260086u.json");

        await hosts.RunAsync();

        var instrumentId = await QueryCdbAsync(connectionString);
        Assert.Single(kafka.ReadFromStart(Topics.InstrumentEvents, 1, Timeout, key: instrumentId));
    }

    [Fact]
    public async Task Candidate_redelivered_by_kafka_is_applied_once()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        await using var hosts = new PipelineHosts(connectionString, kafka.Options, CandidateTransport.Kafka);
        await hosts.InitializeAsync();
        await hosts.LandAsync("batch-cdb", "inoa", "cdb-cdbr260086u.json");
        await hosts.RunAsync();
        var outboxBefore = await CountAsync(connectionString, "SELECT count(*) FROM outbox");

        await ExecuteAsync(connectionString, "DELETE FROM normalizer_processed");
        await hosts.RunAsync();

        Assert.Equal(1, await CountAsync(connectionString, "SELECT count(*) FROM candidate_inbox"));
        Assert.Equal(outboxBefore, await CountAsync(connectionString, "SELECT count(*) FROM outbox"));
    }

    [Fact]
    public async Task Kafka_handler_ignores_an_event_id_already_applied_even_with_other_content()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        await using var hosts = new PipelineHosts(connectionString, kafka.Options, CandidateTransport.Kafka);
        await hosts.InitializeAsync();
        await hosts.LandAsync("batch-cdb", "inoa", "cdb-cdbr260086u.json");
        await hosts.RunAsync();
        var handler = hosts.Master.Services.GetRequiredService<KafkaCandidateHandler>();
        var applied = await AppliedCandidateAsync(connectionString);
        // Outra observação: aplicada de verdade, viraria claims novos.
        var changed = applied with { Data = applied.Data with { ObservedAt = applied.Data.ObservedAt.AddDays(1) } };
        var claimsBefore = await CountAsync(connectionString, "SELECT count(*) FROM claim");

        await handler.HandleAsync(changed, CancellationToken.None);
        var afterSameEventId = await CountAsync(connectionString, "SELECT count(*) FROM claim");
        await handler.HandleAsync(changed with { EventId = "evt-" + Guid.CreateVersion7().ToString("n") }, CancellationToken.None);

        Assert.Equal(claimsBefore, afterSameEventId);
        Assert.True(await CountAsync(connectionString, "SELECT count(*) FROM claim") > claimsBefore);
    }

    private static async Task<EventEnvelope<InstrumentCandidate>> AppliedCandidateAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT envelope::text FROM candidate_inbox", connection);
        var envelope = (string)(await command.ExecuteScalarAsync())!;
        return JsonSerializer.Deserialize<EventEnvelope<InstrumentCandidate>>(envelope)!;
    }

    private static async Task<string> QueryCdbAsync(string connectionString)
    {
        using var api = new QueryApiFactory(connectionString);
        using var response = await api.CreateClient().GetAsync("/instruments/by-alias?idType=CETIP_CODE&idValue=CDBR260086U");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var instrument = Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray());
        Assert.Equal("CDB", instrument.GetProperty("kind").GetString());
        return instrument.GetProperty("instrumentId").GetString()!;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
