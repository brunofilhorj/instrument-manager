using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Enrichment.Outbox;
using InstrumentManager.Enrichment.Pipeline;
using InstrumentManager.Integration.Tests.Quality;
using InstrumentManager.Quality.Endpoints;
using InstrumentManager.Quality.Issues;
using Microsoft.Extensions.DependencyInjection;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// The pipeline and the Quality API over the same database, with the test carrying the events that Kafka would.
/// </summary>
public abstract class EnrichmentApprovalBed(PostgresFixture postgres) : EnrichmentPipelineBed(postgres)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private QualityApiFactory _quality = null!;

    protected HttpClient Curator { get; private set; } = null!;

    private protected IServiceProvider QualityServices => _quality.Services;

    protected override Task StartAsync()
    {
        _quality = new QualityApiFactory(ConnectionString, Clock);
        Curator = _quality.CreateClient();
        return Task.CompletedTask;
    }

    public override async Task DisposeAsync()
    {
        Curator.Dispose();
        await _quality.DisposeAsync();
        await base.DisposeAsync();
    }

    /// <summary>Receives an item and takes what it says to the Quality.</summary>
    protected async Task SendAsync(EnrichmentReceived item)
    {
        await ReceiveAsync(item);
        await ToQualityAsync();
    }

    /// <returns>The events for the other consumers.</returns>
    private protected async Task<IReadOnlyList<OutboxMessage>> ToQualityAsync()
    {
        var published = await PublishedAsync();
        foreach (var message in published.Where(message => message.Topic == Topics.Dq))
        {
            var data = message.Payload.Deserialize(EventSchemas.ForEventType(message.Type).DataType)!;
            await _quality.Services.GetRequiredService<DqEventHandler>().HandleAsync(
                new EventEnvelope<object>(
                    message.EventId, message.Type, message.SchemaVersion, message.Subject, message.OccurredAt,
                    message.CorrelationId, message.CausationId, data),
                CancellationToken.None);
        }

        return published.Where(message => message.Topic != Topics.Dq).ToArray();
    }

    /// <summary>Delivers every decision the Quality has made so far. Repeated deliveries are part of the test.</summary>
    protected async Task DeliverDecisionsAsync()
    {
        var handler = new EnrichmentDecisionHandler(Pipeline);
        await using var command = DataSource.CreateCommand(
            "SELECT event_id, subject, correlation_id, payload::text FROM quality_outbox ORDER BY occurred_at, event_id");
        var decisions = new List<EventEnvelope<object>>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                decisions.Add(new EventEnvelope<object>(
                    reader.GetString(0),
                    EventTypes.DqResolved,
                    1,
                    reader.GetString(1),
                    Clock.GetUtcNow(),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    null,
                    JsonSerializer.Deserialize<DqResolved>(reader.GetString(3))!));
            }
        }

        foreach (var decision in decisions)
            await handler.HandleAsync(decision, CancellationToken.None);
    }

    protected async Task<Issue[]> IssuesAsync(string status = "Open") =>
        (await Curator.GetFromJsonAsync<Issue[]>($"/issues?category=EnrichmentApproval&status={status}", Json))!;

    /// <summary>Takes the issue and decides it, as the curator.</summary>
    private protected async Task<HttpResponseMessage> DecideAsync(Issue issue, string decision, string? reason = null)
    {
        await AssignAsync(issue);
        return await Curator.PostAsJsonAsync(
            $"/issues/{issue.IssueId}/decide", new { decision, enrichmentItemId = issue.EnrichmentItemId, reason });
    }

    private protected async Task AssignAsync(Issue issue, string assignee = LocalUsers.Curator)
    {
        using var response = await Curator.PostAsJsonAsync($"/issues/{issue.IssueId}/assign", new { assignee });
        response.EnsureSuccessStatusCode();
    }

    protected static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty(IssueProblems.CodeExtension).GetString());
    }
}
