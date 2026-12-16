using System.Net;
using System.Text.Json;
using InstrumentManager.Domain;
using InstrumentManager.Query.Api.Instruments;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class QueryApiEndpointTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private MasterTestBed Master => new(postgres.ConnectionString);

    [Fact]
    public async Task GetById_ReturnsConsolidatedFieldsVersionAndMarkers()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "API3", (IdentifierType.TICKER, "API3"));
        await Master.ApplyAsync(instrumentId, ObservedAt, ("name", "Api SA"), ("equity.lotSize", 100m));
        using var api = new QueryApiFactory(postgres.ConnectionString);

        using var response = await api.CreateClient().GetAsync($"/instruments/{instrumentId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await JsonAsync(response);
        var instrument = body.RootElement;
        Assert.Equal(instrumentId.ToString(), instrument.GetProperty("instrumentId").GetString());
        Assert.Equal("Equity", instrument.GetProperty("kind").GetString());
        Assert.Equal(1, instrument.GetProperty("version").GetInt64());
        Assert.False(instrument.GetProperty("isPending").GetBoolean());
        Assert.Empty(instrument.GetProperty("heldFields").EnumerateArray());
        Assert.Equal("Api SA", instrument.GetProperty("fields").GetProperty("name").GetString());
        Assert.Equal(100m, instrument.GetProperty("fields").GetProperty("equity").GetProperty("lotSize").GetDecimal());
        var alias = Assert.Single(instrument.GetProperty("aliases").EnumerateArray());
        Assert.Equal("TICKER", alias.GetProperty("idType").GetString());
        Assert.Equal("API3", alias.GetProperty("idValue").GetString());
    }

    [Fact]
    public async Task GetById_WhenInstrumentIsPending_ReturnsPendingMarkerWithoutPublishedVersion()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "APIP3", (IdentifierType.TICKER, "APIP3"));
        await Master.ApplyAsync(
            instrumentId,
            ObservedAt,
            ("identifiers.ISIN", "BRAPIPACNOR1"),
            ("identifiers.ISIN", "BRAPIPACNOR2"));
        using var api = new QueryApiFactory(postgres.ConnectionString);

        using var response = await api.CreateClient().GetAsync($"/instruments/{instrumentId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await JsonAsync(response);
        Assert.True(body.RootElement.GetProperty("isPending").GetBoolean());
        Assert.Equal(0, body.RootElement.GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task GetById_WhenInstrumentIsUnknown_ReturnsNotFound()
    {
        await Master.EnsureSchemaAsync();
        using var api = new QueryApiFactory(postgres.ConnectionString);

        using var response = await api.CreateClient().GetAsync($"/instruments/{Guid.CreateVersion7()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetByAlias_NormalizesTheValueAndReturnsTheInstrument()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "APIA3", (IdentifierType.TICKER, "APIA3"));
        await Master.ApplyAsync(instrumentId, ObservedAt, ("name", "Alias SA"));
        using var api = new QueryApiFactory(postgres.ConnectionString);

        using var response = await api.CreateClient().GetAsync("/instruments/by-alias?idType=ticker&idValue=%20apia3%20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await JsonAsync(response);
        Assert.Equal("TICKER", body.RootElement.GetProperty("idType").GetString());
        Assert.Equal("APIA3", body.RootElement.GetProperty("idValue").GetString());
        Assert.False(body.RootElement.GetProperty("isAmbiguous").GetBoolean());
        var instrument = Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray());
        Assert.Equal(instrumentId.ToString(), instrument.GetProperty("instrumentId").GetString());
    }

    [Theory]
    [InlineData("/instruments/by-alias?idType=FOO&idValue=APIA3", "idType")]
    [InlineData("/instruments/by-alias?idType=5&idValue=APIA3", "idType")]
    [InlineData("/instruments/by-alias?idType=TICKER", "idValue")]
    public async Task GetByAlias_WhenQueryIsInvalid_ReturnsValidationProblem(string url, string invalidParameter)
    {
        await Master.EnsureSchemaAsync();
        using var api = new QueryApiFactory(postgres.ConnectionString);

        using var response = await api.CreateClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await JsonAsync(response);
        Assert.True(body.RootElement.GetProperty("errors").TryGetProperty(invalidParameter, out _));
    }

    [Fact]
    public async Task GetByAlias_WhenNoInstrumentHasTheAlias_ReturnsNotFound()
    {
        await Master.EnsureSchemaAsync();
        using var api = new QueryApiFactory(postgres.ConnectionString);

        using var response = await api.CreateClient().GetAsync("/instruments/by-alias?idType=TICKER&idValue=NOPE3");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetById_WhenAcceptIsFlat_ReturnsFieldsByPath()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "APIF3", (IdentifierType.TICKER, "APIF3"));
        await Master.ApplyAsync(instrumentId, ObservedAt, ("name", "Flat SA"), ("equity.lotSize", 100m));
        using var api = new QueryApiFactory(postgres.ConnectionString);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/instruments/{instrumentId}");
        request.Headers.Accept.ParseAdd(FieldLayouts.FlatMediaType);

        using var response = await api.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(FieldLayouts.FlatMediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Accept", response.Headers.Vary);
        using var body = await JsonAsync(response);
        var fields = body.RootElement.GetProperty("fields");
        Assert.Equal(100m, fields.GetProperty("equity.lotSize").GetDecimal());
        Assert.False(fields.TryGetProperty("equity", out _));
    }

    [Fact]
    public async Task GetById_WhenAcceptIsJson_ReturnsNestedFieldsAndVaryHeader()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "APIN3", (IdentifierType.TICKER, "APIN3"));
        await Master.ApplyAsync(instrumentId, ObservedAt, ("equity.lotSize", 100m));
        using var api = new QueryApiFactory(postgres.ConnectionString);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/instruments/{instrumentId}");
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await api.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Accept", response.Headers.Vary);
        using var body = await JsonAsync(response);
        Assert.Equal(100m, body.RootElement.GetProperty("fields").GetProperty("equity").GetProperty("lotSize").GetDecimal());
    }

    [Fact]
    public async Task GetByAlias_WhenAcceptIsFlat_ReturnsFieldsByPathForEveryInstrument()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "APIL3", (IdentifierType.TICKER, "APIL3"));
        await Master.ApplyAsync(instrumentId, ObservedAt, ("equity.lotSize", 100m));
        using var api = new QueryApiFactory(postgres.ConnectionString);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/instruments/by-alias?idType=TICKER&idValue=APIL3");
        request.Headers.Accept.ParseAdd(FieldLayouts.FlatMediaType);

        using var response = await api.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await JsonAsync(response);
        var instrument = Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray());
        Assert.Equal(100m, instrument.GetProperty("fields").GetProperty("equity.lotSize").GetDecimal());
    }

    [Theory]
    [InlineData("/instruments/{0}")]
    [InlineData("/instruments/by-alias?idType=TICKER&idValue=APIA3")]
    public async Task Get_WhenAcceptIsNotServed_ReturnsNotAcceptable(string url)
    {
        await Master.EnsureSchemaAsync();
        using var api = new QueryApiFactory(postgres.ConnectionString);
        using var request = new HttpRequestMessage(HttpMethod.Get, string.Format(url, Guid.CreateVersion7()));
        request.Headers.Accept.ParseAdd("text/csv");

        using var response = await api.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.NotAcceptable, response.StatusCode);
    }

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());
}
