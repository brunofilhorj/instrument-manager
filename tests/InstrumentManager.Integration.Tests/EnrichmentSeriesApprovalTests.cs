using System.Net;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Integration.Tests;

/// <summary>A series whose suspects are the values too far from the one in effect.</summary>
[Collection(PostgresCollection.Name)]
public sealed class EnrichmentSeriesApprovalTests(PostgresFixture postgres) : EnrichmentApprovalBed(postgres)
{
    protected override async Task StartAsync()
    {
        await base.StartAsync();
        RegisterType(TypeName, EnrichmentShape.Series);
        Policy(ApprovalMode.ManualOnException);
        Build(new Jumps());
        await SendAsync(Item(10));
    }

    [Fact]
    public async Task Suspects_share_one_issue_that_counts_them_and_can_be_decided_meanwhile()
    {
        await SendAsync(Item(50, minutes: 1));
        var seen = Assert.Single(await IssuesAsync());
        await SendAsync(Item(51, minutes: 2));
        await SendAsync(Item(52, minutes: 3));

        var issue = Assert.Single(await IssuesAsync());
        Assert.Equal(seen.EnrichmentItemId, issue.EnrichmentItemId);
        Assert.Contains("2 outras observações", issue.Reason);

        using var response = await DecideAsync(seen, "Approve");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await DeliverDecisionsAsync();
        await ToQualityAsync();

        // Close to the approved value, so nothing is left to ask.
        Assert.Equal(["Applied", "Applied", "Applied", "Applied"], await StatesAsync());
        Assert.Equal(52, await ReadAsync());
        Assert.Empty(await IssuesAsync());
    }

    [Fact]
    public async Task Count_is_told_only_when_it_doubles()
    {
        for (var minute = 1; minute <= 10; minute++)
            await ReceiveAsync(Item(50 + minute, minutes: minute));

        // One for the first suspect, then with 1, 2, 4 and 8 waiting.
        Assert.Equal(5, (await PublishedAsync()).Count(message => message.Type == EventTypes.DqConflictDetected));
    }

    [Fact]
    public async Task Valid_observation_is_applied_while_a_suspect_waits()
    {
        await SendAsync(Item(50, minutes: 1));

        await SendAsync(Item(11, minutes: 2));

        Assert.Equal(11, await ReadAsync());
        Assert.Equal(["Applied", "PendingApproval", "Applied"], await StatesAsync());
        Assert.Single(await IssuesAsync());
    }

    [Fact]
    public async Task Declined_refuses_the_equivalent_ones_and_asks_about_the_next()
    {
        await SendAsync(Item(50, minutes: 1));
        await SendAsync(Item(51, minutes: 2));
        await SendAsync(Item(90, minutes: 3));
        await SendAsync(Item(91, minutes: 4));
        var first = Assert.Single(await IssuesAsync());

        using var response = await DecideAsync(first, "Decline", "Erro da fonte.");
        await DeliverDecisionsAsync();
        await ToQualityAsync();

        Assert.Equal(["Applied", "Declined", "Rejected", "PendingApproval", "Received"], await StatesAsync());
        var next = Assert.Single(await IssuesAsync());
        Assert.NotEqual(first.IssueId, next.IssueId);
        Assert.Equal(90, next.Claims[0].Value.GetProperty("payload").GetProperty("value").GetDecimal());
        Assert.Contains("Outra observação", next.Reason);
        Assert.Equal(10, await ReadAsync());
    }

    [Fact]
    public async Task Refusal_holds_for_the_time_the_type_says()
    {
        await SendAsync(Item(50, minutes: 1));
        using var response = await DecideAsync(Assert.Single(await IssuesAsync()), "Decline", "Erro da fonte.");
        await DeliverDecisionsAsync();

        Clock.Advance(Jumps.HoldsFor - TimeSpan.FromMinutes(1));
        await SendAsync(Item(51, minutes: 2));
        Assert.Empty(await IssuesAsync());

        Clock.Advance(TimeSpan.FromMinutes(1));
        await SendAsync(Item(52, minutes: 3));
        Assert.Single(await IssuesAsync());
        Assert.Equal(["Applied", "Declined", "Rejected", "PendingApproval"], await StatesAsync());
    }

    private sealed class Jumps : ISeriesHandler
    {
        public static readonly TimeSpan HoldsFor = TimeSpan.FromHours(2);

        public string Type => TypeName;

        public TimeSpan DeclineHoldsFor => HoldsFor;

        public ValidationResult Validate(EnrichmentItem item, EnrichmentContext context) =>
            context.Current is { } current && !AreClose(current, item)
                ? ValidationResult.Suspect("Salto grande.")
                : ValidationResult.Valid;

        public bool IsEquivalent(EnrichmentItem declined, EnrichmentItem item) => AreClose(declined, item);

        public Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction transaction, CancellationToken cancellationToken) =>
            transaction.StoreFacetAsync(item, cancellationToken);

        private static bool AreClose(EnrichmentItem left, EnrichmentItem right) => Math.Abs(ValueOf(left) - ValueOf(right)) <= 5;

        private static decimal ValueOf(EnrichmentItem item) => item.Payload.GetProperty("value").GetDecimal();
    }
}
