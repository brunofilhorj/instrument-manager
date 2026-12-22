using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Admin.Api.EventLog;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace InstrumentManager.Integration.Tests.Registry;

/// <summary>
/// T-29a: <c>GET /events</c> junta o diário (envelopes consumidos) com a trilha do Registry, da mais recente
/// para a mais antiga, com filtros e cursor. Só o <c>admin</c> lê.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class EventLogTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Later = DateTimeOffset.UtcNow.AddMinutes(5);

    private AdminApiFactory _api = null!;
    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        _api = new AdminApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        _admin = _api.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _admin.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Events_merge_recorded_envelopes_with_the_registry_trail_newest_first()
    {
        await ProposeAndApproveInoaOffAsync();
        var store = _api.Services.GetRequiredService<EventLogStore>();
        var summary = SummaryEnvelope("batch-zzt240", Later);
        await store.RecordAsync(summary, CancellationToken.None);
        await store.RecordAsync(summary, CancellationToken.None);

        var page = await GetAsync("/events?limit=200");

        var first = page.Items[0];
        Assert.Equal(summary.EventId, first.Id);
        Assert.Equal(Topics.Ingest, first.Origin);
        Assert.Equal(EventTypes.IngestBatchNormalized, first.Type);
        Assert.Equal("inoa:batch-zzt240", first.Subject);
        Assert.Equal("ScopeOff", first.Payload.GetProperty("skipped")[0].GetProperty("reason").GetString());
        Assert.Single(page.Items, item => item.Id == summary.EventId);

        var registry = page.Items.Where(item => item.Origin == EventLogFilter.RegistryOrigin && item.Subject == "SourceProfile/inoa").ToArray();
        Assert.Equal(
            ["registry.activated", "registry.approved", "registry.submitted", "registry.proposed"],
            registry.Where(item => item.Payload.GetProperty("version").GetInt32() == 2).Select(item => item.Type));
        var approved = registry.Single(item => item.Type == "registry.approved");
        Assert.Equal("approver", approved.Actor);
        Assert.Equal(2, approved.Payload.GetProperty("version").GetInt32());
        Assert.Equal("Desligar o Inoa.", registry.Single(item => item.Type == "registry.proposed").Payload.GetProperty("reason").GetString());
        Assert.Equal(1, registry.Single(item => item.Type == "registry.superseded").Payload.GetProperty("version").GetInt32());
        Assert.Equal(page.Items.OrderByDescending(item => item.OccurredAt).Select(item => item.OccurredAt), page.Items.Select(item => item.OccurredAt));
    }

    [Fact]
    public async Task Filters_narrow_by_origin_type_and_text_and_the_cursor_walks_the_pages()
    {
        var store = _api.Services.GetRequiredService<EventLogStore>();
        await store.RecordAsync(SummaryEnvelope("batch-zzt241", Later), CancellationToken.None);
        await store.RecordAsync(SummaryEnvelope("batch-zzt242", Later.AddSeconds(1)), CancellationToken.None);
        await store.RecordAsync(ConflictEnvelope(Later.AddSeconds(2)), CancellationToken.None);

        Assert.All((await GetAsync("/events?origin=registry")).Items, item => Assert.Equal("registry", item.Origin));
        Assert.Equal([EventTypes.DqConflictDetected], (await GetAsync("/events?type=dq.")).Items.Select(item => item.Type));
        Assert.Equal(2, (await GetAsync($"/events?type={EventTypes.IngestBatchNormalized}")).Items.Count);
        Assert.Equal(["inoa:batch-zzt241"], (await GetAsync("/events?q=ZZT241")).Items.Select(item => item.Subject));
        Assert.Empty((await GetAsync("/events?q=100%25")).Items);

        var firstPage = await GetAsync($"/events?origin={Topics.Ingest}&limit=1");
        var secondPage = await GetAsync($"/events?origin={Topics.Ingest}&limit=1&before={firstPage.NextCursor}");
        Assert.Equal("inoa:batch-zzt242", Assert.Single(firstPage.Items).Subject);
        Assert.Equal("inoa:batch-zzt241", Assert.Single(secondPage.Items).Subject);
        Assert.Null(secondPage.NextCursor);
    }

    [Fact]
    public async Task Only_admin_reads_events_and_bad_arguments_are_validation_problems()
    {
        using var reader = _api.CreateClientFor(LocalUsers.Reader);
        using var approver = _api.CreateApproverClient();
        using var anonymous = _api.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/events")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await approver.GetAsync("/events")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/events")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.GetAsync("/events?before=nao-e-cursor")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.GetAsync("/events?limit=0")).StatusCode);
    }

    private async Task ProposeAndApproveInoaOffAsync()
    {
        using var approver = _api.CreateApproverClient();
        var active = await _admin.GetFromJsonAsync<JsonElement>("/registry/items/SourceProfile/inoa/active");
        var content = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(active.GetProperty("content").GetRawText())!;
        content["targets"] = JsonSerializer.SerializeToElement(new[] { new { kinds = Array.Empty<string>(), pathPrefixes = Array.Empty<string>(), mode = "Off" } });
        var draft = await PostAsync(_admin, "/registry/items/SourceProfile/inoa/versions", new { content, reason = "Desligar o Inoa." });
        var versionId = draft.GetProperty("versionId").GetString();
        await PostAsync(_admin, $"/registry/versions/{versionId}/submit", new { });
        await PostAsync(approver, $"/registry/versions/{versionId}/approve", new { reason = "Ok." });
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<EventLogPage> GetAsync(string path)
    {
        var response = await _admin.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<EventLogPage>(JsonSerializerOptions.Web))!;
    }

    private static EventEnvelope<object> SummaryEnvelope(string batchId, DateTimeOffset occurredAt) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.IngestBatchNormalized,
            1,
            "inoa:" + batchId,
            occurredAt,
            batchId,
            null,
            new IngestBatchNormalized("inoa", batchId, "inoa.json", 0, 2, [new SkippedItems(IngestSkipReasons.ScopeOff, "Equity", 1, ["TICKER:" + batchId[6..].ToUpperInvariant()])]));

    private static EventEnvelope<object> ConflictEnvelope(DateTimeOffset occurredAt) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.DqConflictDetected,
            2,
            "019b0000-0000-7000-8000-000000000001",
            occurredAt,
            null,
            null,
            new DqConflictDetected(
                "019b0000-0000-7000-8000-000000000001",
                "fixedIncome.indexPercent",
                [new DisputedClaim("c1", "inoa", JsonSerializer.SerializeToElement(110))],
                "divergência",
                DqCategory.Field,
                Criticality.Critical,
                "CDB"));
}
