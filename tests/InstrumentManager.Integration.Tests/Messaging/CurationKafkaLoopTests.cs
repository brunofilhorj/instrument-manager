using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Master;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Quality;
using InstrumentManager.Quality.Issues;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Critério de saída da Fase 1 (requisito 10, segundo item): o conflito crítico vai do Master ao Quality e a decisão
/// volta ao Master, tudo pelo <c>im.dq.v1</c>, com os hosts de verdade. A issue ganha dono, a decisão publica o
/// instrumento e nenhuma das duas outbox fica com evento parado.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class CurationKafkaLoopTests(PostgresFixture postgres, KafkaFixture kafka) : IAsyncLifetime
{
    private const string RatePath = "fixedIncome.indexPercent";
    private const string CetipCode = "CDBR260086U";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private string _connectionString = string.Empty;
    private PipelineHosts _hosts = null!;
    private QualityKafkaFactory _quality = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _hosts = new PipelineHosts(_connectionString, kafka.Options, CandidateTransport.Inbox);
        await _hosts.InitializeAsync();
        await MasterDqConsumer.StartAsync(CancellationToken.None);
        _quality = new QualityKafkaFactory(_connectionString, kafka.Options);
        _ = _quality.Services;
    }

    public async Task DisposeAsync()
    {
        await MasterDqConsumer.StopAsync(CancellationToken.None);
        await _quality.DisposeAsync();
        await _hosts.DisposeAsync();
    }

    private IHostedService MasterDqConsumer =>
        _hosts.Master.Services.GetServices<IHostedService>().OfType<KafkaConsumerHost<object>>().Single();

    [Fact]
    public async Task Critical_conflict_goes_to_quality_and_the_decision_comes_back_through_kafka()
    {
        await _hosts.LandAsync("batch-cdb", KnownSources.Inoa, "cdb-cdbr260086u.json");
        await _hosts.Normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None);
        var instrumentId = await InstrumentIdAsync();
        await InsertRivalRateAsync(instrumentId, 112m);
        await _hosts.Master.Services.GetRequiredService<CandidateInbox>().DrainAsync(CancellationToken.None);
        await _hosts.DispatchOutboxAsync();

        using var query = new QueryApiFactory(_connectionString);
        var reader = query.CreateClient();
        Assert.True((await ByAliasAsync(reader)).GetProperty("isPending").GetBoolean());

        await ConsumerGroupLag.WaitUntilCaughtUpAsync(
            kafka.Options.BootstrapServers, QualityServiceCollectionExtensions.ConsumerGroup, Topics.Dq, Timeout);
        var issue = Assert.Single(await _quality.Services.GetRequiredService<IssueStore>().ListAsync(
            new IssueFilter(IssueStatus.Open, DqCategory.Field, null, instrumentId.ToString(), RatePath, null),
            CancellationToken.None));
        Assert.Equal(Criticality.Critical, issue.Criticality);
        var inoa = Assert.Single(issue.Claims, claim => claim.SourceId == KnownSources.Inoa);

        var curator = ApiAuth.CreateAuthenticatedClient(_quality, LocalUsers.Curator);
        await PostAsync(curator, $"/issues/{issue.IssueId}/assign", new { assignee = LocalUsers.Curator });
        await PostAsync(curator, $"/issues/{issue.IssueId}/decide", new { claimId = inoa.ClaimId });

        await WaitUntilAsync(async () => await CountAsync("SELECT count(*) FROM quality_outbox WHERE published_at IS NULL") == 0
                                         && await CountAsync("SELECT count(*) FROM quality_outbox") > 0);
        await ConsumerGroupLag.WaitUntilCaughtUpAsync(
            kafka.Options.BootstrapServers, MasterServiceCollectionExtensions.DqConsumerGroup, Topics.Dq, Timeout);
        await _hosts.DispatchOutboxAsync();

        var published = await ByAliasAsync(reader);
        Assert.False(published.GetProperty("isPending").GetBoolean());
        Assert.Equal(inoa.Value.GetDecimal(), published.GetProperty("fields").GetProperty("fixedIncome").GetProperty("indexPercent").GetDecimal());

        var decided = await _quality.Services.GetRequiredService<IssueStore>().GetAsync(issue.IssueId, CancellationToken.None);
        Assert.Equal(IssueStatus.Resolved, decided!.Issue.Status);
        Assert.Equal(LocalUsers.Curator, decided.Issue.Assignee);
        Assert.Equal(1, await CountAsync(
            $"SELECT count(*) FROM outbox WHERE type = '{EventTypes.InstrumentCreated}' AND subject = '{instrumentId}' AND published_at IS NOT NULL"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM outbox WHERE published_at IS NULL"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM quality_outbox WHERE published_at IS NULL"));
    }

    private async Task<JsonElement> ByAliasAsync(HttpClient client)
    {
        using var response = await client.GetAsync($"/instruments/by-alias?idType=CETIP_CODE&idValue={CetipCode}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray()).Clone();
    }

    private static async Task PostAsync(HttpClient client, string uri, object body)
    {
        using var response = await client.PostAsJsonAsync(uri, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<Guid> InstrumentIdAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT instrument_id FROM instrument_aliases WHERE id_type = 'CETIP_CODE' AND id_value = @code AND valid_to IS NULL",
            connection);
        command.Parameters.AddWithValue("code", CetipCode);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Nenhuma fonte real além do Inoa informa a taxa: o claim rival entra direto, como no <c>cdb-conflict.sh</c>.</summary>
    private async Task InsertRivalRateAsync(Guid instrumentId, decimal rate)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO claim (claim_id, instrument_id, path, value, source_id, observed_at, recorded_at, confidence, mode)
            VALUES (@claim_id, @instrument_id, @path, @value, 'outro', now(), now(), 1, 'Active')
            """,
            connection);
        command.Parameters.AddWithValue("claim_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("path", RatePath);
        command.Parameters.Add(new NpgsqlParameter("value", NpgsqlTypes.NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(rate) });
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("A condição não foi atingida a tempo.");
            await Task.Delay(100);
        }
    }

    /// <summary>
    /// O Quality com o Kafka ligado e todos os serviços de fundo, como no compose: consumidor do <c>im.dq.v1</c>,
    /// worker da outbox e job de SLA. Sem Registry, valem os padrões do código.
    /// </summary>
    private sealed class QualityKafkaFactory(string connectionString, KafkaOptions kafka) : WebApplicationFactory<IssueStore>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(AuthServiceCollectionExtensions.LocalEnvironment);
            builder.UseSetting($"ConnectionStrings:{QualityServiceCollectionExtensions.ConnectionStringName}", connectionString);
            builder.UseSetting($"{QualityServiceCollectionExtensions.KafkaSection}:Enabled", "true");
            builder.UseSetting($"{QualityServiceCollectionExtensions.KafkaSection}:BootstrapServers", kafka.BootstrapServers);
            builder.UseSetting($"{QualityServiceCollectionExtensions.KafkaSection}:SchemaRegistryUrl", kafka.SchemaRegistryUrl);
        }
    }
}
