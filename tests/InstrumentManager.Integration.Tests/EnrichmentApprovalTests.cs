using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Enrichment.Pipeline;
using InstrumentManager.Quality.Endpoints;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Sla;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class EnrichmentApprovalTests(PostgresFixture postgres) : EnrichmentApprovalBed(postgres)
{
    [Fact]
    public async Task Approved_item_is_applied_with_who_decided()
    {
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1));
        var issue = Assert.Single(await IssuesAsync());
        Assert.Equal("synthetic:demo:item-1", issue.InstrumentId);
        Assert.Equal(TypeName, issue.Path);
        Assert.Equal(Criticality.Critical, issue.Criticality);
        Assert.Null(await ReadAsync());

        using var response = await DecideAsync(issue, "Approve");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await DeliverDecisionsAsync();
        await DeliverDecisionsAsync();

        Assert.Equal(1, await ReadAsync());
        Assert.Equal(["Applied"], await StatesAsync());
        var applied = DataOf<EnrichmentApplied>(Assert.Single(await ToQualityAsync()));
        Assert.Equal("curator", applied.DecidedBy);
    }

    [Fact]
    public async Task Declined_content_stays_refused_and_opens_no_other_issue()
    {
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1));
        var issue = Assert.Single(await IssuesAsync());

        await AssertProblemAsync(await DecideAsync(issue, "Decline"), HttpStatusCode.BadRequest, IssueError.MissingFieldCode);
        using var response = await DecideAsync(issue, "Decline", "Valor errado.");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await DeliverDecisionsAsync();
        var rejected = DataOf<EnrichmentRejected>(Assert.Single(await ToQualityAsync()));
        Assert.Equal(["Valor errado."], rejected.Reasons);
        Assert.Equal("curator", rejected.DecidedBy);

        await SendAsync(Item(1, minutes: 5));

        Assert.Equal(["Declined"], await StatesAsync());
        Assert.Empty(await IssuesAsync());
        Assert.Null(await ReadAsync());
    }

    [Fact]
    public async Task Metrics_tell_how_many_wait_and_for_how_long()
    {
        using var metrics = new ApprovalQueueMetrics();
        using var listener = new BacklogListener(metrics);
        using var worker = new ApprovalQueueWorker(DataSource, metrics, Clock, NullLogger<ApprovalQueueWorker>.Instance);
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1));
        Clock.Advance(TimeSpan.FromHours(2));
        await worker.MeasureAsync(CancellationToken.None);
        Assert.Equal((1, TimeSpan.FromHours(2)), listener.Read(Source, TypeName));

        using var response = await DecideAsync(Assert.Single(await IssuesAsync()), "Approve");
        await DeliverDecisionsAsync();
        await worker.MeasureAsync(CancellationToken.None);

        Assert.Equal((0, TimeSpan.Zero), listener.Read(Source, TypeName));
    }

    [Fact]
    public async Task Applied_content_sent_again_opens_no_issue()
    {
        Policy(ApprovalMode.Automatic);
        await SendAsync(Item(1));
        Policy(ApprovalMode.Manual);

        await SendAsync(Item(1, minutes: 5));

        Assert.Empty(await IssuesAsync());
    }

    [Fact]
    public async Task Decision_about_a_replaced_item_is_a_conflict()
    {
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1));
        var seen = Assert.Single(await IssuesAsync());

        await SendAsync(Item(2, minutes: 1));

        await AssertProblemAsync(await DecideAsync(seen, "Approve"), HttpStatusCode.Conflict, IssueError.ItemReplacedCode);
        var current = Assert.Single(await IssuesAsync("Assigned"));
        Assert.Equal(seen.IssueId, current.IssueId);
        Assert.NotEqual(seen.EnrichmentItemId, current.EnrichmentItemId);
    }

    [Fact]
    public async Task Decision_that_crosses_with_a_new_item_is_ignored_and_the_new_one_gets_its_issue()
    {
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1));
        var seen = Assert.Single(await IssuesAsync());

        // The Quality has not heard of the second item when the curator approves the first.
        await ReceiveAsync(Item(2, minutes: 1));
        using var response = await DecideAsync(seen, "Approve");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await DeliverDecisionsAsync();
        await ToQualityAsync();

        Assert.Null(await ReadAsync());
        Assert.Equal(["Superseded", "PendingApproval"], await StatesAsync());
        Assert.NotEqual(seen.IssueId, Assert.Single(await IssuesAsync()).IssueId);
    }

    [Fact]
    public async Task Issue_shows_the_item_and_the_content_in_effect()
    {
        Policy(ApprovalMode.Automatic);
        await SendAsync(Item(1));
        Policy(ApprovalMode.Manual);

        await SendAsync(Item(2, minutes: 1, instruments: ["instr-1", "instr-2"]));

        var issue = Assert.Single(await IssuesAsync());
        Assert.Equal(issue.EnrichmentItemId, issue.Claims[0].ClaimId);
        Assert.Equal([2m, 1m], issue.Claims.Select(claim => claim.Value.GetProperty("payload").GetProperty("value").GetDecimal()));
        Assert.Equal([2, 1], issue.Claims.Select(claim => claim.Value.GetProperty("instrumentIds").GetArrayLength()));
    }

    [Fact]
    public async Task Issue_closes_by_itself_when_nothing_waits_any_more()
    {
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1));
        Policy(ApprovalMode.Automatic);

        await SendAsync(Item(2, minutes: 1));

        Assert.Empty(await IssuesAsync());
        Assert.Equal(IssueDecisions.Cleared, Assert.Single(await IssuesAsync("Resolved")).Decision);
        Assert.Equal(2, await ReadAsync());
    }

    [Fact]
    public async Task Selection_is_decided_item_by_item()
    {
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1, key: "a"));
        await SendAsync(Item(2, key: "b", instruments: "instr-2"));
        var issues = await IssuesAsync();

        using var response = await Curator.PostAsJsonAsync("/issues/approvals/decide", new
        {
            decision = "Approve",
            items = new[]
            {
                new { issueId = issues[0].IssueId, enrichmentItemId = issues[0].EnrichmentItemId },
                new { issueId = issues[1].IssueId, enrichmentItemId = (string?)Guid.NewGuid().ToString() },
            },
        });
        var results = (await response.Content.ReadFromJsonAsync<ApprovalResult[]>())!;
        await DeliverDecisionsAsync();

        Assert.Equal([true, false], results.Select(result => result.Decided));
        Assert.Equal(IssueError.ItemReplacedCode, results[1].Code);
        Assert.Equal(1, await ReadAsync());
        Assert.Null(await ReadAsync("instr-2"));
    }

    [Fact]
    public async Task Selection_takes_the_free_item_and_refuses_the_one_of_somebody_else()
    {
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1, key: "a"));
        await SendAsync(Item(2, key: "b", instruments: "instr-2"));
        var issues = await IssuesAsync();
        await AssignAsync(issues[1], "ana");

        using var response = await Curator.PostAsJsonAsync("/issues/approvals/decide", new
        {
            decision = "Approve",
            items = issues.Select(issue => new { issueId = issue.IssueId, enrichmentItemId = issue.EnrichmentItemId }),
        });
        var results = (await response.Content.ReadFromJsonAsync<ApprovalResult[]>())!;

        Assert.Equal([null, IssueError.NotAssignedCode], results.Select(result => result.Code));
        Assert.Equal(LocalUsers.Curator, Assert.Single(await IssuesAsync("Resolved")).Assignee);
        var detail = await Curator.GetFromJsonAsync<JsonElement>($"/issues/{issues[0].IssueId}");
        Assert.Equal(
            ["Opened", "Assigned", "Resolved"],
            detail.GetProperty("events").EnumerateArray().Select(item => item.GetProperty("action").GetString()));
    }

    [Fact]
    public async Task Approval_is_neither_dismissed_nor_decided_as_a_field()
    {
        Policy(ApprovalMode.Manual);
        await SendAsync(Item(1));
        var issue = Assert.Single(await IssuesAsync());
        await AssignAsync(issue);

        await AssertProblemAsync(
            await Curator.PostAsync($"/issues/{issue.IssueId}/dismiss", null), HttpStatusCode.BadRequest, IssueError.InvalidDecisionCode);
        await AssertProblemAsync(await DecideAsync(issue, "Dismiss"), HttpStatusCode.BadRequest, IssueError.InvalidDecisionCode);
    }

    [Fact]
    public async Task Approval_escalates_by_the_criticality_even_with_several_classes()
    {
        Policy(ApprovalMode.Manual);
        var item = Item(1, instruments: ["instr-1", "instr-2"]);
        await SendAsync(item with { References = [item.References[0], item.References[1] with { InstrumentKind = "CDB" }] });

        Clock.Advance(TimeSpan.FromDays(10));
        await QualityServices.GetRequiredService<SlaJob>().RunOnceAsync(CancellationToken.None);

        var issue = Assert.Single(await IssuesAsync());
        Assert.Null(issue.InstrumentKind);
        Assert.Equal(EscalationStage.Alert, issue.SlaStage);
    }
}
