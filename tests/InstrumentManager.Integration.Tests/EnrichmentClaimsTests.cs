using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Enrichment.Outbox;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Criterion 6.2: a field of the registry from a source that creates no instrument only counts after approval, and
/// then competes in the survivorship.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class EnrichmentClaimsTests(PostgresFixture postgres) : EnrichmentApprovalBed(postgres)
{
    private const string Path = "issuer.cnpj";
    private const string Cnpj = "05000005000138";

    private MasterTestBed _master = null!;
    private Guid _instrumentId;

    protected override async Task StartAsync()
    {
        await base.StartAsync();
        RegisterType(RegistryDefaults.InstrumentAttributes);
        _master = new MasterTestBed(ConnectionString, new PolicyWithSource());
        _instrumentId = await _master.NewInstrumentAsync(InstrumentKind.Equity, "ENBR3", (IdentifierType.TICKER, "ENBR3"));
    }

    [Fact]
    public async Task Approved_field_becomes_a_claim_of_the_source_and_wins()
    {
        await SendAsync(Attributes(Cnpj));
        Assert.Equal(0, await ClaimsAsync());

        using var response = await DecideAsync(Assert.Single(await IssuesAsync()), "Approve");
        await DeliverDecisionsAsync();
        var candidate = await ToMasterAsync();

        Assert.Equal((Source, Observed), (candidate.SourceId, candidate.ObservedAt));
        Assert.Equal(1, await ClaimsAsync());
        Assert.Equal(Cnpj, await ResolvedAsync());
    }

    [Fact]
    public async Task Declined_field_changes_nothing()
    {
        await SendAsync(Attributes(Cnpj));

        using var response = await DecideAsync(Assert.Single(await IssuesAsync()), "Decline", "CNPJ de outro emissor.");
        await DeliverDecisionsAsync();

        Assert.DoesNotContain(await ToQualityAsync(), message => message.Type == EventTypes.InstrumentCandidate);
        Assert.Equal(0, await ClaimsAsync());
        Assert.Null(await ResolvedAsync());
    }

    [Fact]
    public async Task Same_field_again_renews_the_claim_without_another_approval()
    {
        Policy(ApprovalMode.Automatic, type: "instrumentAttributes");
        await ReceiveAsync(Attributes(Cnpj));
        await ToMasterAsync();
        Policy(ApprovalMode.Manual, type: "instrumentAttributes");

        await ReceiveAsync(Attributes(Cnpj, minutes: 60));
        var candidate = await ToMasterAsync();

        Assert.Equal(Observed.AddMinutes(60), candidate.ObservedAt);
        Assert.Equal(2, await ClaimsAsync());
        Assert.Empty(await IssuesAsync());
    }

    [Fact]
    public async Task Close_and_empty_values_are_refused()
    {
        Policy(ApprovalMode.Automatic, type: "instrumentAttributes");

        await ReceiveAsync(Attributes(Cnpj) with { Operation = EnrichmentOperation.Close });
        await ReceiveAsync(Attributes(null, minutes: 1));

        Assert.All(await PublishedAsync(), message => Assert.Equal(EventTypes.EnrichmentRejected, message.Type));
        Assert.Equal(["Rejected", "Rejected"], await StatesAsync("TICKER:ENBR3"));
    }

    private EnrichmentReceived Attributes(string? cnpj, int minutes = 0) =>
        new(
            Source,
            "instrumentAttributes",
            1,
            "TICKER:ENBR3",
            EnrichmentOperation.Upsert,
            nameof(SourceMode.Active),
            [new ResolvedReference("instrument", true, _instrumentId.ToString(), "Equity")],
            Observed.AddMinutes(minutes),
            JsonSerializer.SerializeToElement(new Dictionary<string, string?> { [Path] = cnpj }));

    private async Task<InstrumentCandidate> ToMasterAsync()
    {
        OutboxMessage message = Assert.Single(await ToQualityAsync(), message => message.Type == EventTypes.InstrumentCandidate);
        Assert.Equal(Topics.InstrumentCandidate, message.Topic);
        var candidate = DataOf<InstrumentCandidate>(message);
        await _master.ApplyAsync(new EventEnvelope<InstrumentCandidate>(
            message.EventId, message.Type, message.SchemaVersion, message.Subject, message.OccurredAt,
            message.CorrelationId, message.CausationId, candidate));
        return candidate;
    }

    private Task<long> ClaimsAsync() =>
        ScalarAsync<long>($"SELECT count(*) FROM claim WHERE path = '{Path}' AND source_id = '{Source}' AND mode = 'Active'");

    private Task<string?> ResolvedAsync() =>
        ScalarAsync<string?>($"SELECT value #>> '{{}}' FROM resolved_field WHERE path = '{Path}' ORDER BY recorded_at DESC LIMIT 1");

    private sealed class PolicyWithSource : IRegistryConfig<FieldPolicySet>
    {
        public FieldPolicySet Current { get; } = RegistryConfigs.SeedWithSourceOrder("inoa", Source);

        public RegistryConfigOrigin Origin => RegistryConfigOrigin.CodeDefault;

        public int? Version => null;
    }
}
