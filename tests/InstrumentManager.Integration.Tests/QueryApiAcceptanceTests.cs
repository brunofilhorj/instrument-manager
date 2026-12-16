using System.Net;
using System.Text.Json;
using InstrumentManager.Domain;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Aceite da Query API (requirements 7.3). Usa banco próprio porque os samples reais
/// criam aliases globais (CETIP, ticker) que outras classes da coleção também criam.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class QueryApiAcceptanceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private string _connectionString = string.Empty;

    private MasterTestBed Master => new(_connectionString);

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ByCetipAlias_ReturnsTheConsolidatedCdb()
    {
        var sample = InoaSamples.Map("cdb-cdbr260086u.json", ObservedAt);
        var instrumentId = await Master.NewInstrumentAsync(sample);
        await Master.ApplyAsync(instrumentId, sample);
        using var api = new QueryApiFactory(_connectionString);

        using var response = await api.CreateClient().GetAsync("/instruments/by-alias?idType=CETIP_CODE&idValue=CDBR260086U");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await JsonAsync(response);
        var instrument = Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray());
        Assert.Equal(instrumentId.ToString(), instrument.GetProperty("instrumentId").GetString());
        Assert.Equal("CDB", instrument.GetProperty("kind").GetString());
        Assert.Equal(1, instrument.GetProperty("version").GetInt64());
        var fields = instrument.GetProperty("fields");
        Assert.Equal("CDB", fields.GetProperty("fixedIncome.type").GetString());
        Assert.Equal("CDI", fields.GetProperty("fixedIncome.indexer").GetString());
        Assert.Equal("2026-10-28", fields.GetProperty("fixedIncome.issueDate").GetString());
        Assert.Equal("2027-01-29", fields.GetProperty("fixedIncome.maturityDate").GetString());
        Assert.Equal(1000m, fields.GetProperty("fixedIncome.nominalValue").GetDecimal());
    }

    [Fact]
    public async Task ByIsin_ReturnsBothLinesOfTheSharedSecurityAndFlagsAmbiguity()
    {
        var fractional = InoaSamples.Map("equities.json", ObservedAt);
        Assert.Contains(fractional.Identifiers, identifier => identifier.Type == IdentifierType.TICKER && identifier.Value == "ENBR3F");
        var fractionalId = await Master.NewInstrumentAsync(fractional);
        await Master.ApplyAsync(fractionalId, fractional);

        // A linha ENBR3 é montada à mão até o sample do lote padrão chegar (T-35).
        var standardId = await Master.NewInstrumentAsync(
            InstrumentKind.Equity,
            "ENBR3",
            (IdentifierType.TICKER, "ENBR3"),
            (IdentifierType.ISIN, "BRENBRACNOR2"));
        await Master.ApplyAsync(standardId, ObservedAt, ("name", "EDP ENERGIAS DO BRASIL ON"));
        using var api = new QueryApiFactory(_connectionString);

        using var response = await api.CreateClient().GetAsync("/instruments/by-alias?idType=ISIN&idValue=BRENBRACNOR2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await JsonAsync(response);
        Assert.True(body.RootElement.GetProperty("isAmbiguous").GetBoolean());
        var tickers = body.RootElement.GetProperty("instruments")
            .EnumerateArray()
            .Select(TickerOf)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["ENBR3", "ENBR3F"], tickers);
    }

    [Fact]
    public async Task AsOf_DistinguishesTheHistoricalViewFromTheCurrentOne()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "HIST3", (IdentifierType.TICKER, "HIST3"));
        await Master.ApplyAsync(instrumentId, ObservedAt, ("name", "Nome Antigo SA"));
        await Master.ApplyAsync(instrumentId, ObservedAt.AddDays(8), ("name", "Nome Novo SA"));
        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();

        using var historical = await client.GetAsync($"/instruments/{instrumentId}?asOf=2026-12-15");
        using var current = await client.GetAsync($"/instruments/{instrumentId}");
        using var beforeExisting = await client.GetAsync($"/instruments/{instrumentId}?asOf=2026-12-01");

        using var historicalBody = await JsonAsync(historical);
        Assert.Equal("2026-12-15", historicalBody.RootElement.GetProperty("asOf").GetString());
        Assert.Equal("Nome Antigo SA", NameOf(historicalBody.RootElement));
        using var currentBody = await JsonAsync(current);
        Assert.Equal(JsonValueKind.Null, currentBody.RootElement.GetProperty("asOf").ValueKind);
        Assert.Equal("Nome Novo SA", NameOf(currentBody.RootElement));
        Assert.Equal(HttpStatusCode.NotFound, beforeExisting.StatusCode);
    }

    [Fact]
    public async Task AsOf_AppliesToTheAliasLookup()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "HISA3", (IdentifierType.TICKER, "HISA3"));
        await Master.ApplyAsync(instrumentId, ObservedAt, ("name", "Nome Antigo SA"));
        await Master.ApplyAsync(instrumentId, ObservedAt.AddDays(8), ("name", "Nome Novo SA"));
        using var api = new QueryApiFactory(_connectionString);

        using var response = await api.CreateClient().GetAsync("/instruments/by-alias?idType=TICKER&idValue=HISA3&asOf=2026-12-15");

        using var body = await JsonAsync(response);
        var instrument = Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray());
        Assert.Equal("Nome Antigo SA", NameOf(instrument));
    }

    private static string? NameOf(JsonElement instrument) =>
        instrument.GetProperty("fields").GetProperty("name").GetString();

    private static string TickerOf(JsonElement instrument) =>
        instrument.GetProperty("aliases")
            .EnumerateArray()
            .Single(alias => alias.GetProperty("idType").GetString() == nameof(IdentifierType.TICKER))
            .GetProperty("idValue")
            .GetString()
        ?? throw new InvalidOperationException("Ticker sem valor.");

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());
}
