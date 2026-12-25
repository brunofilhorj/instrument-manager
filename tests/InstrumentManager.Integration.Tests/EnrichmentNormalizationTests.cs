using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>Enrichment items from a stored batch to the <c>normalizer_outbox</c>, with a source that creates no instrument.</summary>
[Collection(PostgresCollection.Name)]
public sealed class EnrichmentNormalizationTests(PostgresFixture postgres) : EnrichmentNormalizerBed(postgres)
{
    /// <summary>Criterion 3.5: a ticker and the content are enough.</summary>
    [Fact]
    public async Task Item_with_only_a_ticker_goes_on_with_the_instrument_and_its_kind()
    {
        await StartAsync(Target(SourceMode.Active));
        var enbr3 = await RegisterAsync("ENBR3", "A");

        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "enbr3"))) with { Type = "ANALYSIS" });

        var (subject, received) = Assert.Single(await ReceivedAsync());
        Assert.Equal("parceiro:analysis:A-1", subject);
        Assert.Equal((Source, "analysis", "Active"), (received.SourceId, received.Type, received.Mode));
        Assert.Equal(new ResolvedReference("main", true, enbr3.ToString(), "Equity"), Assert.Single(received.References));
        Assert.Equal(10.5m, received.Payload.GetProperty("score").GetDecimal());
        Assert.Equal((0, 1), await PublishedAsync("b1"));
    }

    [Fact]
    public async Task Batch_that_runs_again_does_not_queue_the_items_twice()
    {
        await StartAsync(Target(SourceMode.Shadow));
        await RegisterAsync("ENBR3", "A");
        var item = Item("A-1", Reference("main", ("TICKER", "ENBR3")));

        await NormalizeAsync("b1", item, item);
        await ExecuteAsync("DELETE FROM normalizer_processed");
        Assert.Equal(1, await Service<NormalizerPump>().DrainAsync(CancellationToken.None));

        // The same key twice in one batch is two items, as in a series.
        Assert.Equal(["Shadow", "Shadow"], (await ReceivedAsync()).Select(entry => entry.Item.Mode));
    }

    [Fact]
    public async Task Shared_isin_without_a_ticker_goes_to_quarantine()
    {
        await StartAsync(Target(SourceMode.Active));
        await RegisterAsync("ENBR3", "A");
        await RegisterAsync("ENBR3F", "B");

        await NormalizeAsync("b1", Item("A-1", Reference("main", ("ISIN", Isin))));

        Assert.Empty(await ReceivedAsync());
        Assert.Equal(IngestSkipReasons.Quarantined, await SkipReasonAsync("b1"));
        Assert.Contains("analysis A-1 (main)", await ScalarAsync<string>("SELECT reason FROM quarantine"));
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM normalizer_outbox WHERE type = '{EventTypes.DqConflictDetected}'"));
    }

    [Fact]
    public async Task Item_without_a_released_type_is_skipped_with_the_reason()
    {
        await StartAsync(
            new SourceTarget([], [], SourceMode.Active),
            new SourceTarget([InstrumentKind.Equity], [], SourceMode.Off, ["analysis"]),
            new SourceTarget([], [], SourceMode.Off, ["other"]),
            new SourceTarget([InstrumentKind.FII], [], SourceMode.Active, ["analysis"]));
        await RegisterAsync("ENBR3", "A");
        var reference = Reference("main", ("TICKER", "ENBR3"), ("INTERNAL_CODE", "X-1"));

        await NormalizeAsync("no-target", Item("A-1", reference) with { Type = "other" });
        await NormalizeAsync("off-for-the-kind", Item("A-1", reference));
        await NormalizeAsync("unregistered", Item("A-1", reference) with { Type = "unknown" });

        Assert.Empty(await ReceivedAsync());
        Assert.Equal(IngestSkipReasons.ScopeOff, await SkipReasonAsync("no-target"));
        Assert.Equal(IngestSkipReasons.ScopeOff, await SkipReasonAsync("off-for-the-kind"));
        Assert.Equal(IngestSkipReasons.UnregisteredType, await SkipReasonAsync("unregistered"));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM instrument_aliases WHERE id_type = 'INTERNAL_CODE'"));
    }

    [Fact]
    public async Task Missing_instrument_holds_a_required_reference_only_and_creates_nothing()
    {
        await StartAsync(Target(SourceMode.Active));
        var enbr3 = await RegisterAsync("ENBR3", "A");
        var found = Reference("found", ("TICKER", "ENBR3"));
        var missing = Reference("missing", ("TICKER", "ZZZZ3"));

        await NormalizeAsync(
            "b1",
            Item("required", found, missing),
            Item("optional", found, missing with { Required = false }),
            Item("none"));

        var received = (await ReceivedAsync()).Select(entry => entry.Item).ToDictionary(item => item.ItemKey);
        Assert.Equal(["none", "optional"], received.Keys.Order());
        Assert.Equal(
            [new ResolvedReference("found", true, enbr3.ToString(), "Equity"), new ResolvedReference("missing", false, null, null)],
            received["optional"].References);
        Assert.Empty(received["none"].References);
        Assert.Equal(IngestSkipReasons.PendingReference, await SkipReasonAsync("b1"));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM instrument"));
    }

    [Fact]
    public async Task Reference_adds_only_the_aliases_the_profile_allows()
    {
        await StartAsync(Target(SourceMode.Active));
        await RegisterAsync("ENBR3", "A");

        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3"), ("INTERNAL_CODE", "X-1"), ("BBG_TICKER", "ENBR3 BZ"))));

        Assert.Single(await ReceivedAsync());
        Assert.Equal(
            "INTERNAL_CODE:X-1:parceiro",
            await ScalarAsync<string>(
                $"SELECT string_agg(id_type || ':' || id_value || ':' || source_system, ',') FROM instrument_aliases WHERE source_system = '{Source}'"));
    }

    [Fact]
    public async Task Content_the_database_refuses_only_drops_its_item()
    {
        await StartAsync(Target(SourceMode.Active));

        await NormalizeAsync("b1", Item("bad") with { Payload = JsonSerializer.SerializeToElement(new { text = "a\0b" }) }, Item("good"));

        Assert.Equal("good", Assert.Single(await ReceivedAsync()).Item.ItemKey);
        Assert.Equal(IngestSkipReasons.Unmapped, await SkipReasonAsync("b1"));
    }

    [Fact]
    public async Task Fields_of_the_registry_follow_the_target_of_each_path()
    {
        await StartAsync(
            new SourceTarget([], ["issuer.cnpj"], SourceMode.Active),
            new SourceTarget([], ["name"], SourceMode.Shadow));
        var enbr3 = await RegisterAsync("ENBR3", "A");

        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3"))) with
        {
            Type = "instrumentAttributes",
            Payload = JsonSerializer.SerializeToElement(new Dictionary<string, string>
            {
                ["issuer.cnpj"] = "05000005000138",
                ["name"] = "Outro nome",
                ["currency"] = "USD",
            }),
        });

        var (_, received) = Assert.Single(await ReceivedAsync());
        var field = Assert.Single(received.Payload.EnumerateObject());
        Assert.Equal(("issuer.cnpj", "05000005000138"), (field.Name, field.Value.GetString()));
        Assert.True(Service<CandidateChannel>().TryRead(out var compared));
        Assert.Equal(enbr3.ToString(), compared!.Data.InstrumentId);
        var claim = Assert.Single(compared.Data.Claims);
        Assert.Equal(("name", "Shadow"), (claim.Path, claim.Mode));
    }

    [Fact]
    public async Task Fields_of_the_registry_need_a_target_that_covers_them()
    {
        await StartAsync(Target(SourceMode.Active));
        await RegisterAsync("ENBR3", "A");

        await NormalizeAsync("b1", Item("A-1", Reference("main", ("TICKER", "ENBR3"))) with
        {
            Type = "instrumentAttributes",
            Payload = JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["issuer.cnpj"] = "1" }),
        });

        Assert.Empty(await ReceivedAsync());
        Assert.Equal(IngestSkipReasons.ScopeOff, await SkipReasonAsync("b1"));
    }
}
