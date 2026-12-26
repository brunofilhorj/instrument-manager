using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Quality.Endpoints;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Quality;

/// <summary>
/// Ciclo da issue, idempotência do consumidor e relatório Shadow. A divergência Shadow não abre issue.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class QualityCurationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private string _connectionString = null!;
    private QualityApiFactory _api = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _api = new QualityApiFactory(_connectionString);
        _client = _api.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Conflict_is_idempotent_and_one_open_issue_per_instrument_and_path()
    {
        var instrumentId = NewInstrument();
        var first = Conflict("evt-1", instrumentId, "fixedIncome.indexRate", "110% contra 112%.", Claim("a", "110%"), Claim("b", "112%"));
        await Handler.HandleAsync(first, CancellationToken.None);
        await Handler.HandleAsync(first, CancellationToken.None);
        await Handler.HandleAsync(
            Conflict("evt-2", instrumentId, "fixedIncome.indexRate", "110% contra 113%.", Claim("a", "110%"), Claim("c", "113%")),
            CancellationToken.None);

        var issues = await GetAsync($"/issues?instrumentId={instrumentId}");
        var detail = await GetAsync($"/issues/{issues[0].GetProperty("issueId").GetGuid()}");

        Assert.Equal(1, issues.GetArrayLength());
        Assert.Equal("Open", issues[0].GetProperty("status").GetString());
        Assert.Equal("110% contra 113%.", issues[0].GetProperty("reason").GetString());
        Assert.Equal("c", issues[0].GetProperty("claims")[1].GetProperty("claimId").GetString());
        Assert.Equal(["Opened", "ConflictObserved"], Actions(detail));
    }

    [Fact]
    public async Task Decide_chooses_a_claim_and_publishes_dq_resolved()
    {
        var instrumentId = NewInstrument();
        await Handler.HandleAsync(
            Conflict("evt-decide", instrumentId, "fixedIncome.indexRate", "Conflito.", Claim("claim-110", "110%"), Claim("claim-112", "112%")),
            CancellationToken.None);
        var issueId = (await GetAsync($"/issues?instrumentId={instrumentId}"))[0].GetProperty("issueId").GetGuid();

        await PostAsync($"/issues/{issueId}/assign", new { assignee = "curator" });
        var decided = await PostAsync($"/issues/{issueId}/decide", new { actor = "bruno", claimId = "claim-110", validTo = "2027-06-30" });

        Assert.Equal("Resolved", decided.GetProperty("issue").GetProperty("status").GetString());
        Assert.Equal("ChooseClaim", decided.GetProperty("issue").GetProperty("decision").GetString());
        Assert.Equal("claim-110", decided.GetProperty("issue").GetProperty("winningClaimId").GetString());
        Assert.Equal("2027-06-30", decided.GetProperty("issue").GetProperty("validTo").GetString());
        Assert.Equal(["Opened", "Assigned", "Resolved"], Actions(decided));

        var payload = await OutboxPayloadAsync(instrumentId);
        Assert.Equal(EventTypes.DqResolved, payload.Type);
        Assert.Equal("ChooseClaim", payload.Body.GetProperty("Decision").GetString());
        Assert.Equal("claim-110", payload.Body.GetProperty("WinningClaimId").GetString());
        Assert.Equal("curator", payload.Body.GetProperty("DecidedBy").GetString());
        Assert.Equal("Field", payload.Body.GetProperty("Category").GetString());
        Assert.Equal(issueId.ToString(), payload.Body.GetProperty("IssueId").GetString());
        Assert.Equal("2027-06-30", payload.Body.GetProperty("ValidTo").GetString());
        Assert.Equal(JsonValueKind.Null, payload.Body.GetProperty("Value").ValueKind);
    }

    [Fact]
    public async Task Informing_a_value_publishes_it_and_a_field_dismiss_does_not()
    {
        var informed = NewInstrument();
        await Handler.HandleAsync(
            Conflict("evt-value", informed, "fixedIncome.indexRate", "Conflito.", Claim("a", "110%"), Claim("b", "112%")),
            CancellationToken.None);
        var informedId = (await GetAsync($"/issues?instrumentId={informed}"))[0].GetProperty("issueId").GetGuid();
        await AssignAsync(informedId);
        await PostAsync($"/issues/{informedId}/decide", new { actor = "bruno", value = Json("\"110%\""), validTo = "2027-01-01" });

        var informedPayload = await OutboxPayloadAsync(informed);
        Assert.Equal("", informedPayload.Body.GetProperty("WinningClaimId").GetString());
        Assert.Equal("InformValue", informedPayload.Body.GetProperty("Decision").GetString());
        Assert.Equal("110%", informedPayload.Body.GetProperty("Value").GetString());

        var dismissed = NewInstrument();
        await Handler.HandleAsync(
            Conflict("evt-dismiss", dismissed, "fixedIncome.indexRate", "Conflito.", Claim("a", "110%"), Claim("b", "112%")),
            CancellationToken.None);
        var dismissedId = (await GetAsync($"/issues?instrumentId={dismissed}"))[0].GetProperty("issueId").GetGuid();
        await AssignAsync(dismissedId);
        var detail = await PostAsync($"/issues/{dismissedId}/dismiss", new { actor = "bruno" });

        Assert.Equal("Dismissed", detail.GetProperty("issue").GetProperty("status").GetString());
        Assert.Equal(0, await OutboxCountAsync(dismissed));
    }

    [Fact]
    public async Task Dismissing_an_identity_conflict_publishes_dq_resolved_without_a_target()
    {
        var instrumentId = NewInstrument();
        await Handler.HandleAsync(IdentityConflict("evt-identity", instrumentId, "line-1"), CancellationToken.None);
        var issueId = await IssueIdAsync(instrumentId);

        await AssignAsync(issueId);
        await PostAsync($"/issues/{issueId}/dismiss", new { quarantineId = "line-1" });

        var payload = await OutboxPayloadAsync(instrumentId);
        Assert.Equal("Dismiss", payload.Body.GetProperty("Decision").GetString());
        Assert.Equal("Identity", payload.Body.GetProperty("Category").GetString());
        Assert.Equal("line-1", payload.Body.GetProperty("QuarantineId").GetString());
        Assert.Equal(JsonValueKind.Null, payload.Body.GetProperty("TargetInstrumentId").ValueKind);
    }

    [Fact]
    public async Task Identity_decision_about_a_replaced_line_is_refused_and_the_current_one_is_accepted()
    {
        var instrumentId = NewInstrument();
        await Handler.HandleAsync(IdentityConflict("evt-line-1", instrumentId, "line-1"), CancellationToken.None);
        var issueId = await IssueIdAsync(instrumentId);
        await AssignAsync(issueId);
        await Handler.HandleAsync(IdentityConflict("evt-line-2", instrumentId, "line-2"), CancellationToken.None);

        using var noLine = await _client.PostAsJsonAsync($"/issues/{issueId}/decide", new { targetInstrumentId = instrumentId });
        using var noLineDismiss = await _client.PostAsync($"/issues/{issueId}/dismiss", null);
        using var stale = await _client.PostAsJsonAsync(
            $"/issues/{issueId}/decide", new { targetInstrumentId = instrumentId, quarantineId = "line-1" });
        using var staleDismiss = await _client.PostAsJsonAsync($"/issues/{issueId}/dismiss", new { quarantineId = "line-1" });

        await AssertProblemAsync(noLine, HttpStatusCode.BadRequest, IssueError.MissingFieldCode);
        await AssertProblemAsync(noLineDismiss, HttpStatusCode.BadRequest, IssueError.MissingFieldCode);
        await AssertProblemAsync(stale, HttpStatusCode.Conflict, IssueError.ItemReplacedCode);
        await AssertProblemAsync(staleDismiss, HttpStatusCode.Conflict, IssueError.ItemReplacedCode);
        Assert.Equal(0, await OutboxCountAsync(instrumentId));
        var current = (await GetAsync($"/issues/{issueId}")).GetProperty("issue").GetProperty("quarantineId").GetString();
        Assert.Equal("line-2", current);

        await PostAsync($"/issues/{issueId}/decide", new { targetInstrumentId = instrumentId, quarantineId = current });
        Assert.Equal("line-2", (await OutboxPayloadAsync(instrumentId)).Body.GetProperty("QuarantineId").GetString());
    }

    [Fact]
    public async Task Pending_reference_is_closed_by_a_dismiss_or_when_the_wait_ends()
    {
        const string path = DqConflictDetected.PendingReferencePath;
        var dismissed = NewInstrument();
        var cleared = NewInstrument();
        foreach (var key in new[] { dismissed, cleared })
        {
            var conflict = Conflict("evt-" + key, key, path, "Sem instrumento.");
            await Handler.HandleAsync(
                conflict with { Data = (DqConflictDetected)conflict.Data with { Category = DqCategory.PendingReference } }, CancellationToken.None);
        }

        await AssignAsync(await IssueIdAsync(dismissed));
        await PostAsync($"/issues/{await IssueIdAsync(dismissed)}/dismiss", new { });
        await Handler.HandleAsync(Cleared("evt-other", cleared, path, DqCategory.Field), CancellationToken.None);
        Assert.Equal("Open", (await GetAsync($"/issues?instrumentId={cleared}"))[0].GetProperty("status").GetString());
        await Handler.HandleAsync(Cleared("evt-cleared", cleared, path, DqCategory.PendingReference), CancellationToken.None);

        Assert.Equal("PendingReference", (await OutboxPayloadAsync(dismissed)).Body.GetProperty("Category").GetString());
        var detail = await GetAsync($"/issues/{await IssueIdAsync(cleared)}");
        Assert.Equal("Resolved", detail.GetProperty("issue").GetProperty("status").GetString());
        Assert.Equal("Cleared", detail.GetProperty("issue").GetProperty("decision").GetString());
        Assert.Equal("system", detail.GetProperty("issue").GetProperty("decidedBy").GetString());
        Assert.Equal(["Opened", "Resolved"], Actions(detail));
        Assert.Equal(0, await OutboxCountAsync(cleared));
    }

    [Fact]
    public async Task Invalid_decision_unknown_issue_and_bad_filter_fail_without_writing()
    {
        var instrumentId = NewInstrument();
        await Handler.HandleAsync(
            Conflict("evt-bad", instrumentId, "fixedIncome.indexRate", "Conflito.", Claim("a", "110%"), Claim("b", "112%")),
            CancellationToken.None);
        var issueId = (await GetAsync($"/issues?instrumentId={instrumentId}"))[0].GetProperty("issueId").GetGuid();

        using var unassigned = await _client.PostAsJsonAsync($"/issues/{issueId}/decide", new { claimId = "a" });
        using var unassignedDismiss = await _client.PostAsync($"/issues/{issueId}/dismiss", null);
        await AssignAsync(issueId, "ana");
        using var ofSomebodyElse = await _client.PostAsJsonAsync($"/issues/{issueId}/decide", new { claimId = "a" });
        await AssignAsync(issueId);
        using var missingChoice = await _client.PostAsJsonAsync($"/issues/{issueId}/decide", new { actor = "bruno" });
        using var unknown = await _client.PostAsJsonAsync($"/issues/{Guid.CreateVersion7()}/assign", new { actor = "ana", assignee = "bruno" });
        using var badFilter = await _client.GetAsync("/issues?status=waiting");
        await PostAsync($"/issues/{issueId}/decide", new { actor = "bruno", claimId = "a" });
        using var again = await _client.PostAsJsonAsync($"/issues/{issueId}/decide", new { actor = "bruno", claimId = "b" });

        foreach (var refused in new[] { unassigned, unassignedDismiss, ofSomebodyElse })
            await AssertProblemAsync(refused, HttpStatusCode.Conflict, IssueError.NotAssignedCode);
        await AssertProblemAsync(missingChoice, HttpStatusCode.BadRequest, IssueError.InvalidDecisionCode);
        await AssertProblemAsync(unknown, HttpStatusCode.NotFound, IssueError.NotFoundCode);
        await AssertProblemAsync(badFilter, HttpStatusCode.BadRequest, IssueError.InvalidFilterCode);
        await AssertProblemAsync(again, HttpStatusCode.Conflict, IssueError.InvalidTransitionCode);
        Assert.Equal(1, await OutboxCountAsync(instrumentId));
    }

    [Fact]
    public async Task Shadow_divergence_feeds_the_source_report_and_does_not_open_an_issue()
    {
        var instrumentId = NewInstrument();
        var sourceId = "nelogica-" + Guid.CreateVersion7().ToString("n");
        var divergence = new EventEnvelope<object>(
            "evt-shadow",
            EventTypes.DqShadowDivergenceDetected,
            1,
            instrumentId,
            DateTimeOffset.UtcNow,
            null,
            null,
            new DqShadowDivergenceDetected(
                instrumentId,
                "name",
                sourceId,
                Json("\"EDP\""),
                Json("\"EDP Energias\""),
                "PriorityThenFreshness"));
        await Handler.HandleAsync(divergence, CancellationToken.None);
        await Handler.HandleAsync(divergence, CancellationToken.None);
        await Handler.HandleAsync(
            divergence with
            {
                EventId = "evt-shadow-2",
                Data = new DqShadowDivergenceDetected(
                    instrumentId,
                    "currency",
                    sourceId,
                    Json("\"BRL\""),
                    Json("\"USD\""),
                    "PriorityThenFreshness"),
            },
            CancellationToken.None);

        var report = await GetAsync($"/shadow/sources/{sourceId}");
        var issues = await GetAsync($"/issues?instrumentId={instrumentId}");

        Assert.Equal(0, issues.GetArrayLength());
        Assert.Equal(2, report.GetProperty("divergenceCount").GetInt32());
        Assert.Equal(["currency", "name"], report.GetProperty("coveredPaths").EnumerateArray().Select(path => path.GetString()).Order());
        Assert.Equal(2, report.GetProperty("divergencesByPath").GetArrayLength());
    }

    [Fact]
    public async Task Notifications_list_the_user_and_their_roles_and_mark_as_read()
    {
        var store = _api.Services.GetRequiredService<NotificationStore>();
        var userId = await store.NotifyAsync(new NotificationDraft("curator", null, "Sua issue", null), CancellationToken.None);
        await store.NotifyAsync(new NotificationDraft(null, "curator", "Fila crítica", null), CancellationToken.None);
        await store.NotifyAsync(new NotificationDraft("bob", null, "De outro", null), CancellationToken.None);

        var visible = await GetAsync("/notifications");
        var marked = await PostAsync($"/notifications/{userId}/read", new { });
        var again = await PostAsync($"/notifications/{userId}/read", new { });
        using var unknown = await _client.PostAsync($"/notifications/{Guid.CreateVersion7()}/read", null);

        Assert.Equal(["Fila crítica", "Sua issue"], visible.EnumerateArray().Select(item => item.GetProperty("subject").GetString()).Order());
        Assert.False(string.IsNullOrEmpty(marked.GetProperty("readAt").GetString()));
        Assert.Equal(marked.GetProperty("readAt").GetString(), again.GetProperty("readAt").GetString());
        await AssertProblemAsync(unknown, HttpStatusCode.NotFound, NotificationError.NotFoundCode);
    }

    private Task AssignAsync(Guid issueId, string assignee = "curator") =>
        PostAsync($"/issues/{issueId}/assign", new { assignee });

    private DqEventHandler Handler => _api.Services.GetRequiredService<DqEventHandler>();

    private static EventEnvelope<object> Conflict(
        string eventId,
        string instrumentId,
        string path,
        string reason,
        params DisputedClaim[] claims) =>
        new(
            eventId,
            EventTypes.DqConflictDetected,
            1,
            instrumentId,
            DateTimeOffset.UtcNow,
            "corr-" + eventId,
            null,
            new DqConflictDetected(instrumentId, path, claims, reason, DqCategory.Field, Criticality.Critical, "Cdb"));

    private static EventEnvelope<object> IdentityConflict(string eventId, string instrumentId, string quarantineId) =>
        new(
            eventId,
            EventTypes.DqConflictDetected,
            1,
            instrumentId,
            DateTimeOffset.UtcNow,
            null,
            null,
            new DqConflictDetected(
                instrumentId,
                DqConflictDetected.IdentityPath,
                [Claim(instrumentId, instrumentId), Claim("other", "other")],
                "ISIN em dois instrumentos.",
                DqCategory.Identity,
                QuarantineId: quarantineId));

    private static EventEnvelope<object> Cleared(string eventId, string key, string path, DqCategory category) =>
        new(eventId, EventTypes.DqConflictCleared, 1, key, DateTimeOffset.UtcNow, null, null, new DqConflictCleared(key, path, category, "Resolvido."));

    private async Task<Guid> IssueIdAsync(string instrumentId) =>
        (await GetAsync($"/issues?instrumentId={instrumentId}"))[0].GetProperty("issueId").GetGuid();

    private static DisputedClaim Claim(string claimId, string value) =>
        new(claimId, "source-" + claimId, Json($"\"{value}\""));

    private static string NewInstrument() => "inst-" + Guid.CreateVersion7().ToString("n");

    private async Task<JsonElement> PostAsync(string path, object body)
    {
        using var response = await _client.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await BodyAsync(response);
    }

    private async Task<JsonElement> GetAsync(string path)
    {
        using var response = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await BodyAsync(response);
    }

    private async Task<(string Type, JsonElement Body)> OutboxPayloadAsync(string subject)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT type, payload::text FROM quality_outbox WHERE subject = @subject",
            connection);
        command.Parameters.AddWithValue("subject", subject);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), Json(reader.GetString(1)));
    }

    private async Task<int> OutboxCountAsync(string subject)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM quality_outbox WHERE subject = @subject",
            connection);
        command.Parameters.AddWithValue("subject", subject);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static IEnumerable<string?> Actions(JsonElement detail) =>
        detail.GetProperty("events").EnumerateArray().Select(item => item.GetProperty("action").GetString());

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await BodyAsync(response);
        Assert.Equal(code, problem.GetProperty(IssueProblems.CodeExtension).GetString());
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        Json(await response.Content.ReadAsStringAsync());

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
