using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Exit criteria of the enrichment conveyor (section 8 of the requirements), with a made-up source and type that only
/// exist in the Registry and in <c>samples/synthetic</c>.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class EnrichmentExitCriteriaTests(PostgresFixture postgres, KafkaFixture kafka) : IAsyncLifetime
{
    private const string Type = "analystNote";
    private const string Ticker = "ENBR3F";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private EnrichmentStack _stack = null!;

    public async Task InitializeAsync()
    {
        _stack = await EnrichmentStack.StartAsync(await postgres.CreateIsolatedDatabaseAsync(), kafka.Options);
        await _stack.ActivateAsync(nameof(EnrichmentType), Type, Sample("analyst-note.type"));
        await _stack.ActivateAsync(nameof(SourceProfile), "partner-demo", Sample("partner-demo.profile"));
        await _stack.WaitForConfigurationAsync<EnrichmentType>(Type, 1);
        await _stack.WaitForConfigurationAsync<SourceProfile>("partner-demo", 1);
    }

    public async Task DisposeAsync() => await _stack.DisposeAsync();

    [Fact]
    public async Task Made_up_type_goes_through_approval_and_then_straight_after_the_policy_changes()
    {
        await RegisterInstrumentAsync();
        await _stack.SendAsync(Note("note-buy"));
        var issue = await ApprovalIssueAsync();
        Assert.Empty(await _stack.EnrichmentsAsync(Ticker, Type));

        var issueUrl = $"/issues/{issue.GetProperty("issueId").GetString()}";
        await EnrichmentStack.PostAsync(_stack.Curator, issueUrl + "/assign", new { assignee = LocalUsers.Curator });
        await EnrichmentStack.PostAsync(
            _stack.Curator,
            issueUrl + "/decide",
            new { decision = "Approve", enrichmentItemId = issue.GetProperty("enrichmentItemId").GetString() });
        await WaitForRatingAsync("Buy");

        await AutomaticAsync();
        await _stack.SendAsync(Note("note-hold"));
        await WaitForRatingAsync("Hold");
        Assert.Empty(await _stack.OpenIssuesAsync(DqCategory.EnrichmentApproval));
    }

    [Fact]
    public async Task Bad_item_holds_nothing_back_and_the_pending_reference_settles_by_itself()
    {
        await AutomaticAsync();
        var cdb = Note("note-cdb");
        await _stack.SendAsync(Note("note-invalid"), cdb with { Type = "neverRegistered" }, Note("note-buy"), cdb);

        // The instruments only come after the items that cite them.
        await RegisterInstrumentAsync();
        await WaitForRatingAsync("Buy");
        await _stack.AddToInboxAsync("cdb-cdbr260086u.json");
        await EnrichmentStack.WaitUntilAsync(
            async () => await _stack.InstrumentAsync("CDBR260086U", $"&include={Type}", "CETIP_CODE") is { ValueKind: JsonValueKind.Object } found
                && found.GetProperty("enrichments").GetProperty(Type).GetArrayLength() == 1,
            "the note of the CDB");
        Assert.Single(await _stack.EnrichmentsAsync(Ticker, Type));
    }

    [Fact]
    public async Task Item_forms_one_trace_from_landing_to_the_applied_event()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var tracing = OpenTelemetry.Sdk.CreateTracerProviderBuilder()
            .AddSource(TelemetryServiceCollectionExtensions.InstrumentManagerSources)
            .AddProcessor(new CollectingProcessor(spans))
            .Build();
        await AutomaticAsync();
        await RegisterInstrumentAsync();

        await _stack.SendAsync(Note("note-buy"));
        await WaitForRatingAsync("Buy");
        await EnrichmentStack.WaitUntilAsync(
            () => Task.FromResult(spans.Any(span => span.OperationName == $"{Topics.EnrichmentEvents} publish")), "the applied event");

        var published = spans.First(span => span.OperationName == $"{Topics.EnrichmentEvents} publish");
        var names = spans.Where(span => span.TraceId == published.TraceId).Select(span => span.OperationName).ToHashSet();
        Assert.Contains("landing store", names);
        Assert.Contains("normalizer normalize", names);
        Assert.Contains($"{Topics.EnrichmentReceived} publish", names);
        Assert.Contains($"{Topics.EnrichmentReceived} process", names);
    }

    private async Task<JsonElement> ApprovalIssueAsync()
    {
        IReadOnlyList<JsonElement> open = [];
        await EnrichmentStack.WaitUntilAsync(
            async () => (open = await _stack.OpenIssuesAsync(DqCategory.EnrichmentApproval)).Count > 0, "the approval issue");
        return Assert.Single(open);
    }

    private async Task RegisterInstrumentAsync()
    {
        await _stack.AddToInboxAsync("equities.json");
        await _stack.WaitForInstrumentAsync(Ticker);
    }

    private async Task AutomaticAsync()
    {
        await _stack.ActivateAsync(nameof(EnrichmentPolicy), Type, Sample("analyst-note.policy-automatic"));
        await _stack.WaitForConfigurationAsync<EnrichmentPolicy>(Type, 1);
    }

    private Task WaitForRatingAsync(string rating) =>
        EnrichmentStack.WaitUntilAsync(
            async () => (await _stack.EnrichmentsAsync(Ticker, Type)).SingleOrDefault() is { ValueKind: JsonValueKind.Object } note
                && note.GetProperty("rating").GetString() == rating,
            $"rating {rating}");

    private static EnrichmentSubmission Note(string name) => Sample(name).Deserialize<EnrichmentSubmission>(Json)!;

    private static JsonElement Sample(string name) =>
        JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(InoaSamples.SyntheticPathOf($"{name}.json")));

    private sealed class CollectingProcessor(ConcurrentQueue<Activity> spans) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data) => spans.Enqueue(data);
    }
}
