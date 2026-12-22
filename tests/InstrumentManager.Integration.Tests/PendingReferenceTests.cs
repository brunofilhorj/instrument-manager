using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Pending;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Sources.Nelogica;

namespace InstrumentManager.Integration.Tests;

/// <summary>Items that cite an instrument that does not exist yet (criterion 5.3).</summary>
[Collection(PostgresCollection.Name)]
public sealed class PendingReferenceTests(PostgresFixture postgres) : EnrichmentNormalizerBed(postgres)
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Item_goes_on_by_itself_when_the_instrument_shows_up()
    {
        await StartAsync(Target(SourceMode.Active));
        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3"))));
        await RegisterAsync("OTHR3", "Z", isin: null);
        Assert.Equal(0, await DrainAsync());

        var enbr3 = await RegisterAsync("ENBR3", "A");
        Assert.Equal(1, await DrainAsync());

        var received = Assert.Single(await ReceivedAsync()).Item;
        Assert.Equal(new ResolvedReference("main", true, enbr3.ToString(), "Equity"), Assert.Single(received.References));
        Assert.Equal(10.5m, received.Payload.GetProperty("score").GetDecimal());
        Assert.Equal(0L, await PendingCountAsync());
        Assert.Equal(0, await DrainAsync());
        Assert.Empty(await DqAsync());
    }

    [Fact]
    public async Task Metrics_tell_how_many_wait_and_for_how_long()
    {
        await StartAsync(Target(SourceMode.Active));
        using var metrics = new BacklogListener(Service<PendingReferenceMetrics>());
        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3"))));
        Clock.Advance(TimeSpan.FromHours(5));
        await NormalizeAsync("b2", Item("A-2", Reference("main", ("TICKER", "ENBR3"))));
        await DrainAsync();
        Assert.Equal((2, TimeSpan.FromHours(5)), metrics.Read(Source, "analysis"));

        await RegisterAsync("ENBR3", "A");
        await DrainAsync();
        Assert.Equal((0, TimeSpan.Zero), metrics.Read(Source, "analysis"));
    }

    [Fact]
    public async Task Newer_item_takes_the_place_of_the_one_that_waits_and_keeps_the_deadline()
    {
        await StartAsync(Target(SourceMode.Active));
        var item = Item("A-1", Reference("main", ("TICKER", "ENBR3")));
        await NormalizeAsync("b1", item);
        Clock.Advance(TimeSpan.FromDays(2));
        await NormalizeAsync("b2", item with { ObservedAt = ObservedAt.AddDays(2), Payload = JsonSerializer.SerializeToElement(new { score = 2 }) });
        await NormalizeAsync("late", item with { ObservedAt = ObservedAt.AddDays(1) });
        Assert.Equal(1L, await PendingCountAsync());

        Clock.Advance(TimeSpan.FromDays(1));
        await DrainAsync();
        Assert.Equal([EventTypes.DqConflictDetected], (await DqAsync()).Select(entry => entry.Type));

        await RegisterAsync("ENBR3", "A");
        await DrainAsync();
        Assert.Equal(2, Assert.Single(await ReceivedAsync()).Item.Payload.GetProperty("score").GetInt32());
    }

    [Fact]
    public async Task Expired_item_opens_one_issue_creates_nothing_and_still_goes_on_later()
    {
        await StartAsync(Target(SourceMode.Active));
        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3"))));
        Clock.Advance(SourceProfile.DefaultPendingReferenceTtl - TimeSpan.FromSeconds(1));
        await DrainAsync();
        Assert.Empty(await DqAsync());

        Clock.Advance(TimeSpan.FromSeconds(1));
        await DrainAsync();
        await DrainAsync();

        var conflict = Assert.Single(await DqAsync()).Payload.Deserialize<DqConflictDetected>()!;
        Assert.Equal("parceiro:analysis:A-1", conflict.InstrumentId);
        Assert.Equal((DqConflictDetected.PendingReferencePath, DqCategory.PendingReference), (conflict.Path, conflict.Category));
        Assert.Equal(Criticality.Normal, conflict.Criticality);
        Assert.Equal("TICKER:ENBR3", Assert.Single(conflict.Claims).ClaimId);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM instrument"));

        await RegisterAsync("ENBR3", "A");
        Assert.Equal(1, await DrainAsync());
        Assert.Single(await ReceivedAsync());
        Assert.Equal([EventTypes.DqConflictDetected, EventTypes.DqConflictCleared], (await DqAsync()).Select(entry => entry.Type));
    }

    [Fact]
    public async Task Item_that_goes_on_with_other_references_closes_the_wait()
    {
        await StartAsync(Target(SourceMode.Active));
        await RegisterAsync("ENBR3", "A");
        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ZZZZ3"))));
        Clock.Advance(SourceProfile.DefaultPendingReferenceTtl);
        await DrainAsync();

        await NormalizeAsync("b2", Item("A-1", Reference("main", ("TICKER", "ENBR3"))));

        Assert.Equal(0L, await PendingCountAsync());
        Assert.Equal(EventTypes.DqConflictCleared, (await DqAsync())[^1].Type);
    }

    [Fact]
    public async Task Optional_reference_publishes_again_when_it_resolves_and_never_opens_an_issue()
    {
        await StartAsync(Target(SourceMode.Active));
        await RegisterAsync("ENBR3", "A");
        var optional = Reference("other", ("TICKER", "LATE3")) with { Required = false };
        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3")), optional), Item("A-2", optional with { Identifiers = [new("TICKER", "NEVR3")] }));
        Assert.Equal(2, (await ReceivedAsync()).Count);

        await RegisterAsync("LATE3", "L", isin: null);
        await DrainAsync();
        var again = (await ReceivedAsync()).Select(entry => entry.Item).Where(item => item.ItemKey == "A-1").ToArray();
        Assert.Equal(2, again.Length);
        Assert.Single(again, item => item.References.All(reference => reference.InstrumentId is not null));

        Clock.Advance(SourceProfile.DefaultPendingReferenceTtl);
        await DrainAsync();
        Assert.Equal(0L, await PendingCountAsync());
        Assert.Empty(await DqAsync());
    }

    [Fact]
    public async Task Curator_dismiss_drops_the_item()
    {
        await StartAsync(Target(SourceMode.Active));
        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3"))), Item("A-2", Reference("main", ("TICKER", "ENBR3"))));

        await Service<IdentityDecisionApplier>().ApplyAsync(new EventEnvelope<DqResolved>(
            "evt-1", EventTypes.DqResolved, 1, "parceiro:analysis:A-1", Clock.GetUtcNow(), null, null,
            new DqResolved("parceiro:analysis:A-1", DqConflictDetected.PendingReferencePath, "Dismiss", "", "ana", DqCategory.PendingReference)));

        await RegisterAsync("ENBR3", "A");
        await DrainAsync();
        Assert.Equal("A-2", Assert.Single(await ReceivedAsync()).Item.ItemKey);
    }

    [Fact]
    public async Task Candidate_of_a_source_that_creates_nothing_goes_on_with_a_new_event_id()
    {
        await StartAsync(Target(SourceMode.Active));
        var candidates = Service<CandidateChannel>();
        await NormalizeRawAsync("nelogica", NelogicaFormats.Json, "n1", File.ReadAllBytes(FixturePath("ticker-not-in-cadastro.json")));
        Assert.True(candidates.TryRead(out var waiting));
        Assert.Null(waiting!.Data.InstrumentId);

        var instrument = await RegisterAsync("NLGX3", "N", isin: null);
        Assert.Equal(1, await DrainAsync());

        Assert.True(candidates.TryRead(out var resolved));
        Assert.Equal(instrument.ToString(), resolved!.Data.InstrumentId);
        Assert.Equal((waiting.Data.SourceId, waiting.Data.ObservedAt), (resolved.Data.SourceId, resolved.Data.ObservedAt));
        Assert.Equal(waiting.Data.Claims.Count, resolved.Data.Claims.Count);
        Assert.NotEqual(waiting.EventId, resolved.EventId);
        Assert.Equal(0L, await PendingCountAsync());
    }

    private static string FixturePath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "InstrumentManager.slnx")) && !Directory.Exists(Path.Combine(directory.FullName, ".kiro")))
            directory = directory.Parent;
        return Path.Combine(directory.FullName, "tests", "fixtures", "nelogica", fileName);
    }

    private Task<int> DrainAsync() => Service<PendingReferencePump>().DrainAsync(CancellationToken.None);

    private Task<long> PendingCountAsync() => ScalarAsync<long>("SELECT count(*) FROM pending_references");
}
