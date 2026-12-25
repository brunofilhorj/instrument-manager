using System.Text.Json;
using InstrumentManager.Domain;

namespace InstrumentManager.Integration.Tests;

/// <summary>A debenture follows the same rules as the CDB once issued, and has a class of its own in the queries.</summary>
[Collection(PostgresCollection.Name)]
public sealed class DebentureAcceptanceTests(PostgresFixture postgres)
{
    private const string Sample = "2026-12-24/debts.json";
    private const string RatePath = "fixedIncome.fixedRate";

    // ADAG12 was issued on 2026-12-15.
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Rate_change_after_issue_is_held()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        var master = new MasterTestBed(connectionString);
        var debenture = InoaSamples.Map(Sample, "ADAG12", ObservedAt);
        var instrumentId = await master.NewInstrumentAsync(debenture);
        Assert.True((await master.ApplyAsync(instrumentId, debenture)).Published);
        var issued = await ReadAsync(connectionString, instrumentId);
        Assert.Equal(15.01m, issued.FixedRate);
        Assert.Empty(issued.Held);

        var changed = await master.ApplyAsync(instrumentId, ObservedAt.AddHours(1), (RatePath, 16m));

        Assert.False(changed.Published);
        var after = await ReadAsync(connectionString, instrumentId);
        Assert.Equal(15.01m, after.FixedRate);
        Assert.Contains(RatePath, after.Held);
    }

    [Theory]
    [InlineData("Debenture", "ADAG12")]
    [InlineData("CDB", "CDBX26019B8")]
    public async Task Listing_by_class_brings_only_that_class(string kind, string expected)
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        var master = new MasterTestBed(connectionString);
        var ids = new Dictionary<string, Guid>();
        foreach (var symbol in new[] { "ADAG12", "CDBX26019B8", "LF0026004SG" })
        {
            var sample = InoaSamples.Map(Sample, symbol, ObservedAt);
            ids[symbol] = await master.NewInstrumentAsync(sample);
            await master.ApplyAsync(ids[symbol], sample);
        }

        using var api = new QueryApiFactory(connectionString);
        using var body = JsonDocument.Parse(await api.CreateClient().GetStringAsync($"/instruments?kind={kind}"));

        var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(ids[expected], item.GetProperty("instrumentId").GetGuid());
        Assert.Equal(kind, item.GetProperty("kind").GetString());
    }

    private static async Task<(decimal FixedRate, string?[] Held)> ReadAsync(string connectionString, Guid instrumentId)
    {
        using var api = new QueryApiFactory(connectionString);
        using var body = JsonDocument.Parse(await api.CreateClient().GetStringAsync($"/instruments/{instrumentId}"));
        var root = body.RootElement;
        return (
            root.GetProperty("fields").GetProperty("fixedIncome").GetProperty("fixedRate").GetDecimal(),
            root.GetProperty("heldFields").EnumerateArray().Select(path => path.GetString()).ToArray());
    }
}
