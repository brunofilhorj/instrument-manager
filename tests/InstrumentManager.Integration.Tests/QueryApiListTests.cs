using System.Net;
using System.Text.Json;
using InstrumentManager.Domain;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// <c>GET /instruments</c>. Cada teste usa um banco próprio, porque a listagem enxerga todos os instrumentos.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class QueryApiListTests(PostgresFixture postgres)
{
    private const string BankCnpj = "05000005000138";

    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task List_ReturnsTheSummaryWithALinkToTheFullInstrument()
    {
        var (master, api) = await NewApiAsync();
        using var _ = api;
        var instrumentId = await NewCdbAsync(master, "CDBLIST1", "CDI", "2027-01-29");

        using var body = await GetAsync(api, "/instruments");

        var item = Assert.Single(Items(body));
        Assert.Equal(instrumentId, Id(item));
        Assert.Equal("CDBLIST1", item.GetProperty("name").GetString());
        Assert.Equal("CDB", item.GetProperty("kind").GetString());
        Assert.Equal("Active", item.GetProperty("status").GetString());
        Assert.Equal(1, item.GetProperty("version").GetInt64());
        Assert.Equal(BankCnpj, item.GetProperty("issuerCnpj").GetString());
        Assert.Equal("RIOBM", item.GetProperty("issuerName").GetString());
        Assert.Equal("CDI", item.GetProperty("indexer").GetString());
        Assert.Equal("2027-01-29", item.GetProperty("maturityDate").GetString());
        Assert.Equal("CDBLIST1", Assert.Single(item.GetProperty("aliases").EnumerateArray()).GetProperty("idValue").GetString());
        Assert.False(item.TryGetProperty("fields", out var _));
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("nextCursor").ValueKind);

        using var full = await GetAsync(api, item.GetProperty("href").GetString()!);
        Assert.Equal(instrumentId, Id(full.RootElement));
    }

    [Fact]
    public async Task List_WithoutLimit_ReturnsTenPerPageAndTheCursorReachesTheRest()
    {
        var (master, api) = await NewApiAsync();
        using var _ = api;
        var expected = new List<Guid>();
        for (var index = 0; index < 12; index++)
            expected.Add(await NewCdbAsync(master, $"CDBPAGE{index}", "CDI", "2027-01-29"));

        using var first = await GetAsync(api, "/instruments?kind=CDB");
        using var second = await GetAsync(
            api, $"/instruments?kind=CDB&cursor={first.RootElement.GetProperty("nextCursor").GetString()}");

        Assert.Equal(10, Items(first).Count);
        Assert.Equal(2, Items(second).Count);
        Assert.Equal(JsonValueKind.Null, second.RootElement.GetProperty("nextCursor").ValueKind);
        Assert.Equal(expected.Order(), Items(first).Concat(Items(second)).Select(Id).Order());
    }

    [Fact]
    public async Task List_WhenThePageIsExactlyFull_HasNoNextCursor()
    {
        var (master, api) = await NewApiAsync();
        using var _ = api;
        await NewCdbAsync(master, "CDBFULL1", "CDI", "2027-01-29");
        await NewCdbAsync(master, "CDBFULL2", "CDI", "2027-01-29");

        using var body = await GetAsync(api, "/instruments?limit=2");

        Assert.Equal(2, Items(body).Count);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("nextCursor").ValueKind);
    }

    [Theory]
    [InlineData("kind=cdb", "CDI27,IPCA28")]
    [InlineData("kind=Equity", "STOCK")]
    [InlineData("kind=GovernmentBond", "")]
    [InlineData("indexer=ipca", "IPCA28")]
    [InlineData("issuerCnpj=05.000.005%2F0001-38", "CDI27,IPCA28")]
    [InlineData("maturityFrom=2027-01-29&maturityTo=2027-01-29", "CDI27")]
    [InlineData("maturityFrom=2027-01-30", "IPCA28")]
    [InlineData("kind=CDB&indexer=CDI&maturityFrom=2028-01-01", "")]
    [InlineData("status=Delisted", "")]
    public async Task List_CombinesTheFilters(string query, string expected)
    {
        var (master, api) = await NewApiAsync();
        using var _ = api;
        await NewCdbAsync(master, "CDI27", "CDI", "2027-01-29");
        await NewCdbAsync(master, "IPCA28", "IPCA", "2028-06-15");
        var stock = await master.NewInstrumentAsync(InstrumentKind.Equity, "STOCK", (IdentifierType.TICKER, "STOCK"));
        await master.ApplyAsync(stock, ObservedAt, ("name", "Stock SA"));

        using var body = await GetAsync(api, $"/instruments?{query}");

        var values = Items(body).Select(item => item.GetProperty("aliases")[0].GetProperty("idValue").GetString());
        Assert.Equal(expected, string.Join(',', values.Order(StringComparer.Ordinal)));
    }

    [Theory]
    [InlineData("tock", "STOCK")]
    [InlineData("companhia", "STOCK")]
    [InlineData(" riobm ", "CDBXA1,CDB_A1")]
    [InlineData("cdb_a", "CDB_A1")]
    [InlineData("%25", "")]
    [InlineData("riobm&indexer=IPCA", "CDBXA1")]
    public async Task List_SearchesNameIssuerAndIdentifiers(string text, string expected)
    {
        var (master, api) = await NewApiAsync();
        using var _ = api;
        await NewCdbAsync(master, "CDB_A1", "CDI", "2027-01-29");
        await NewCdbAsync(master, "CDBXA1", "IPCA", "2028-06-15");
        var stock = await master.NewInstrumentAsync(InstrumentKind.Equity, "STOCK", (IdentifierType.TICKER, "STOCK"));
        await master.ApplyAsync(stock, ObservedAt, ("name", "Companhia SA"));

        using var body = await GetAsync(api, $"/instruments?q={text}");
        using var byId = await GetAsync(api, $"/instruments?q={stock}");

        var values = Items(body).Select(item => item.GetProperty("aliases")[0].GetProperty("idValue").GetString());
        Assert.Equal(expected, string.Join(',', values.Order(StringComparer.Ordinal)));
        Assert.Equal(stock, Id(Assert.Single(Items(byId))));
    }

    [Fact]
    public async Task List_LeavesPendingOutUnlessAsked()
    {
        var (master, api) = await NewApiAsync();
        using var _ = api;
        var pending = await master.NewInstrumentAsync(InstrumentKind.Equity, "PENL3", (IdentifierType.TICKER, "PENL3"));
        await master.ApplyAsync(
            pending, ObservedAt, ("identifiers.ISIN", "BRPENLACNOR1"), ("identifiers.ISIN", "BRPENLACNOR2"));

        using var byDefault = await GetAsync(api, "/instruments");
        using var asked = await GetAsync(api, "/instruments?status=Pending");

        Assert.Empty(Items(byDefault));
        Assert.Equal(pending, Id(Assert.Single(Items(asked))));
    }

    [Fact]
    public async Task List_UsesTheFundItselfAsIssuerOfAListedFund()
    {
        var (master, api) = await NewApiAsync();
        using var _ = api;
        var fund = await master.NewInstrumentAsync(InstrumentKind.FII, "FUND11", (IdentifierType.TICKER, "FUND11"));
        await master.ApplyAsync(fund, ObservedAt, ("fund.cnpj", BankCnpj), ("fund.name", "Fundo Onze"));

        using var body = await GetAsync(api, $"/instruments?issuerCnpj={BankCnpj}");

        Assert.Equal("Fundo Onze", Assert.Single(Items(body)).GetProperty("issuerName").GetString());
    }

    [Theory]
    [InlineData("kind=5", "kind")]
    [InlineData("status=Foo", "status")]
    [InlineData("issuerCnpj=123", "issuerCnpj")]
    [InlineData("maturityFrom=2028-01-01&maturityTo=2027-01-01", "maturityFrom")]
    [InlineData("cursor=abc", "cursor")]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=101", "limit")]
    [InlineData("limit=2&nextCursor=0190f0c0-7c3a-7c2a-8a11-6a2f0e5b9d10", "nextCursor")]
    [InlineData("indexr=CDI", "indexr")]
    [InlineData("asOf=2026-12-01", "asOf")]
    public async Task List_WhenAParameterIsInvalid_ReturnsValidationProblem(string query, string parameter)
    {
        // Parâmetro inválido é recusado antes do banco, então basta o compartilhado.
        using var api = new QueryApiFactory(postgres.ConnectionString);

        using var response = await api.CreateClient().GetAsync($"/instruments?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("errors").TryGetProperty(parameter, out var _));
    }

    [Fact]
    public async Task List_WithoutCredential_ReturnsUnauthorized()
    {
        using var api = new QueryApiFactory(postgres.ConnectionString);

        using var response = await api.CreateAnonymousClient().GetAsync("/instruments");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<(MasterTestBed Master, QueryApiFactory Api)> NewApiAsync()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        var master = new MasterTestBed(connectionString);
        await master.EnsureSchemaAsync();
        return (master, new QueryApiFactory(connectionString));
    }

    private static async Task<Guid> NewCdbAsync(MasterTestBed master, string code, string indexer, string maturity)
    {
        var instrumentId = await master.NewInstrumentAsync(InstrumentKind.CDB, code, (IdentifierType.CETIP_CODE, code));
        await master.ApplyAsync(
            instrumentId,
            ObservedAt,
            ("name", code),
            ("issuer.cnpj", BankCnpj),
            ("issuer.name", "RIOBM"),
            ("fixedIncome.indexer", indexer),
            ("fixedIncome.maturityDate", maturity));
        return instrumentId;
    }

    private static async Task<JsonDocument> GetAsync(QueryApiFactory api, string url)
    {
        using var response = await api.CreateClient().GetAsync(url);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {content}");
        return JsonDocument.Parse(content);
    }

    private static List<JsonElement> Items(JsonDocument body) =>
        body.RootElement.GetProperty("items").EnumerateArray().ToList();

    private static Guid Id(JsonElement instrument) => instrument.GetProperty("instrumentId").GetGuid();
}
