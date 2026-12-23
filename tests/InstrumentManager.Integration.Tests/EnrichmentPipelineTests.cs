using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class EnrichmentPipelineTests(PostgresFixture postgres) : EnrichmentPipelineBed(postgres)
{
    [Fact]
    public async Task Automatic_item_is_applied_and_stored_for_each_instrument()
    {
        Policy(ApprovalMode.Automatic);

        await ReceiveAsync(Item(10, instruments: ["instr-1", "instr-2"]));

        Assert.Equal(10, await ReadAsync());
        Assert.Equal(10, await ReadAsync("instr-2"));
        Assert.Equal(7, await ScalarAsync<int>("SELECT policy_version FROM enrichment_item"));
        var message = Assert.Single(await PublishedAsync());
        Assert.Equal("synthetic:demo:item-1", message.Subject);
        var applied = DataOf<EnrichmentApplied>(message);
        Assert.Equal(["instr-1", "instr-2"], applied.InstrumentIds);
        Assert.Equal(1, applied.Version);
        Assert.Null(applied.DecidedBy);
    }

    [Theory]
    [InlineData(ApprovalMode.Automatic, 1, "Applied")]
    [InlineData(ApprovalMode.Automatic, -1, "Rejected")]
    [InlineData(ApprovalMode.ManualOnException, 1, "Applied")]
    [InlineData(ApprovalMode.ManualOnException, -1, "PendingApproval")]
    [InlineData(ApprovalMode.Manual, 1, "PendingApproval")]
    [InlineData(ApprovalMode.Manual, -1, "PendingApproval")]
    public async Task Policy_and_validity_decide(ApprovalMode approval, int value, string state)
    {
        Build(new SuspectNegatives());
        Policy(approval);

        await ReceiveAsync(Item(value));

        Assert.Equal([state], await StatesAsync());
        Assert.Equal(state == "Applied" ? value : null, await ReadAsync());
    }

    [Theory]
    [InlineData(ApprovalMode.Automatic)]
    [InlineData(ApprovalMode.ManualOnException)]
    [InlineData(ApprovalMode.Manual)]
    public async Task Content_outside_the_schema_is_refused_under_any_policy(ApprovalMode approval)
    {
        Policy(approval);
        var item = Item(1) with { Payload = System.Text.Json.JsonSerializer.SerializeToElement(new { value = "ten" }) };

        await ReceiveAsync(item);

        Assert.Equal(["Rejected"], await StatesAsync());
        Assert.NotEmpty(DataOf<EnrichmentRejected>(Assert.Single(await PublishedAsync())).Reasons);
    }

    [Fact]
    public async Task Unknown_schema_version_is_refused()
    {
        Policy(ApprovalMode.Automatic);

        await ReceiveAsync(Item(1) with { SchemaVersion = 9 });

        var rejected = DataOf<EnrichmentRejected>(Assert.Single(await PublishedAsync()));
        Assert.Contains("schemaVersion 9", Assert.Single(rejected.Reasons));
    }

    [Fact]
    public async Task Type_without_policy_waits_for_approval()
    {
        await ReceiveAsync(Item(1));

        Assert.Equal(["PendingApproval"], await StatesAsync());
    }

    [Fact]
    public async Task Shadow_records_what_would_happen_and_does_nothing()
    {
        Policy(ApprovalMode.Automatic);

        await ReceiveAsync(Item(1, mode: SourceMode.Shadow));
        await ReceiveAsync(Item(1, minutes: 1, mode: SourceMode.Shadow));

        Assert.Equal(["ShadowRecorded"], await StatesAsync());
        Assert.Equal("Apply", await ScalarAsync<string>("SELECT expected_action FROM enrichment_item"));
        Assert.Null(await ReadAsync());
        Assert.Empty(await PublishedAsync());
    }

    [Fact]
    public async Task Redelivered_event_changes_nothing()
    {
        Policy(ApprovalMode.Automatic);
        var eventId = await ReceiveAsync(Item(1));
        await ReceiveAsync(Item(2, minutes: 1));

        await ReceiveAsync(Item(1), eventId);

        Assert.Equal(2, await ReadAsync());
        Assert.Equal(["Applied", "Applied"], await StatesAsync());
    }

    [Fact]
    public async Task Same_content_only_renews_the_date()
    {
        Policy(ApprovalMode.Automatic);
        await ReceiveAsync(Item(1));
        await PublishedAsync();

        await ReceiveAsync(Item(1, minutes: 5));

        Assert.Equal(["Applied"], await StatesAsync());
        Assert.Equal(
            Observed.AddMinutes(5).UtcDateTime,
            await ScalarAsync<DateTime>("SELECT observed_at FROM enrichment_read"));
        Assert.Empty(await PublishedAsync());
    }

    [Fact]
    public async Task New_content_grows_the_version_and_drops_missing_instruments()
    {
        Policy(ApprovalMode.Automatic);
        await ReceiveAsync(Item(1, instruments: ["instr-1", "instr-2"]));

        await ReceiveAsync(Item(1, minutes: 1, instruments: ["instr-2"]));

        Assert.Null(await ReadAsync());
        Assert.Equal(2, await ScalarAsync<long>("SELECT version FROM enrichment_read WHERE instrument_id = 'instr-2'"));
    }

    [Fact]
    public async Task Refused_again_for_the_same_reason_is_told_once()
    {
        Policy(ApprovalMode.Automatic);

        await ReceiveAsync(Item(1) with { SchemaVersion = 9 });
        await ReceiveAsync(Item(1, minutes: 1) with { SchemaVersion = 9 });

        Assert.Equal(["Rejected"], await StatesAsync());
        Assert.Single(await PublishedAsync());
    }

    [Fact]
    public async Task Refused_content_is_applied_once_the_policy_allows_it()
    {
        Build(new SuspectNegatives());
        Policy(ApprovalMode.Automatic);
        await ReceiveAsync(Item(-1));

        Policy(ApprovalMode.ManualOnException);
        await ReceiveAsync(Item(-1, minutes: 1));

        Assert.Equal(["Rejected", "PendingApproval"], await StatesAsync());
    }

    [Fact]
    public async Task Older_state_is_refused_as_out_of_order()
    {
        Policy(ApprovalMode.Automatic);
        await ReceiveAsync(Item(2, minutes: 10));
        await PublishedAsync();

        await ReceiveAsync(Item(1));

        Assert.Equal(2, await ReadAsync());
        var rejected = DataOf<EnrichmentRejected>(Assert.Single(await PublishedAsync()));
        Assert.StartsWith("OutOfOrder", Assert.Single(rejected.Reasons));
    }

    [Fact]
    public async Task Series_takes_any_order_and_the_reading_keeps_the_newest()
    {
        RegisterType(TypeName, EnrichmentShape.Series);
        Policy(ApprovalMode.Automatic);
        await ReceiveAsync(Item(2, minutes: 10));

        await ReceiveAsync(Item(1));
        await ReceiveAsync(Item(1));

        Assert.Equal(["Applied", "Applied"], await StatesAsync());
        Assert.Equal(2, await ReadAsync());
    }

    [Fact]
    public async Task Close_is_applied_by_default_and_removes_the_content()
    {
        Policy(ApprovalMode.Automatic);
        await ReceiveAsync(Item(1));
        Policy(ApprovalMode.Manual);

        await ReceiveAsync(Item(0, minutes: 1, operation: EnrichmentOperation.Close));

        Assert.Null(await ReadAsync());
        Assert.Equal(["Applied", "Applied"], await StatesAsync());
    }

    [Fact]
    public async Task Close_waits_when_the_policy_asks_for_approval()
    {
        Policy(ApprovalMode.Automatic, closeApproval: ApprovalMode.Manual);
        await ReceiveAsync(Item(1));

        await ReceiveAsync(Item(0, minutes: 1, operation: EnrichmentOperation.Close));

        Assert.Equal(1, await ReadAsync());
        Assert.Equal(["Applied", "PendingApproval"], await StatesAsync());
    }

    [Fact]
    public async Task Newer_item_takes_the_place_of_the_one_waiting()
    {
        Policy(ApprovalMode.Manual);
        await ReceiveAsync(Item(1));

        await ReceiveAsync(Item(2, minutes: 1));

        Assert.Equal(["Superseded", "PendingApproval"], await StatesAsync());
    }

    [Fact]
    public async Task Late_repeat_of_the_applied_content_keeps_the_newer_item_waiting()
    {
        Policy(ApprovalMode.Automatic);
        await ReceiveAsync(Item(1));
        Policy(ApprovalMode.Manual);
        await ReceiveAsync(Item(2, minutes: 10));

        await ReceiveAsync(Item(1, minutes: 5));
        Assert.Equal(["Applied", "PendingApproval"], await StatesAsync());

        await ReceiveAsync(Item(1, minutes: 20));
        Assert.Equal(["Applied", "Superseded"], await StatesAsync());
    }

    [Fact]
    public async Task Failure_while_applying_leaves_nothing_behind()
    {
        Build(new Failing());
        Policy(ApprovalMode.Automatic);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ReceiveAsync(Item(1), "event-1"));
        Assert.Empty(await StatesAsync());
        Assert.Empty(await PublishedAsync());

        Build();
        await ReceiveAsync(Item(1), "event-1");
        Assert.Equal(1, await ReadAsync());
    }

    private sealed class Failing : IEnrichmentHandler
    {
        public string Type => TypeName;

        public ValidationResult Validate(EnrichmentItem item, EnrichmentContext context) => ValidationResult.Valid;

        public async Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction transaction, CancellationToken cancellationToken)
        {
            await transaction.StoreFacetAsync(item, cancellationToken);
            throw new InvalidOperationException("boom");
        }
    }
}
