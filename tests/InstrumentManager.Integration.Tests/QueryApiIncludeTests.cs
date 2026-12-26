using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Query.Api.Instruments;

namespace InstrumentManager.Integration.Tests;

/// <summary>Requirement 7.3: the instrument with its enrichments, by id and by alias.</summary>
[Collection(PostgresCollection.Name)]
public sealed class QueryApiIncludeTests(PostgresFixture postgres) : EnrichmentPipelineBed(postgres)
{
    private QueryApiFactory _api = null!;
    private HttpClient _client = null!;
    private Guid _instrumentId;

    protected override async Task StartAsync()
    {
        var master = new MasterTestBed(ConnectionString);
        _instrumentId = await master.NewInstrumentAsync(InstrumentKind.Equity, "ENBR3", (IdentifierType.TICKER, "ENBR3"));
        await master.ApplyAsync(_instrumentId, Observed, ("name", "EDP"), ("equity.lotSize", 100m));
        RegisterType("other", EnrichmentShape.State);
        RegisterType("restricted", EnrichmentShape.State, "partner:demo");
        RegisterType(RegistryDefaults.InstrumentAttributes);
        foreach (var type in new[] { TypeName, "other", "restricted" })
            Policy(ApprovalMode.Automatic, type: type);
        _api = new QueryApiFactory(ConnectionString, Types);
        _client = _api.CreateClient();
    }

    public override async Task DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
        await base.DisposeAsync();
    }

    private string ById => $"/instruments/{_instrumentId}";

    private const string ByAlias = "/instruments/by-alias?idType=TICKER&idValue=ENBR3";

    [Fact]
    public async Task Both_routes_bring_every_item_of_the_types_asked_for()
    {
        var id = _instrumentId.ToString();
        await ReceiveAsync(Item(1, key: "a", instruments: id));
        await ReceiveAsync(Item(2, key: "b", instruments: id) with { SourceId = "another" });
        await ReceiveAsync(Item(3, key: "c", type: "other", instruments: id));

        var instrument = await GetAsync($"{ById}?include=DEMO");
        var enrichments = instrument.GetProperty("enrichments");
        Assert.Equal([TypeName], enrichments.EnumerateObject().Select(type => type.Name));
        var items = enrichments.GetProperty(TypeName).EnumerateArray().ToArray();
        Assert.Equal(["another", Source], items.Select(item => item.GetProperty("sourceId").GetString()));
        Assert.Equal(Observed, items[1].GetProperty("observedAt").GetDateTimeOffset());
        Assert.Equal(1, items[1].GetProperty("version").GetInt64());
        Assert.Equal(1, items[1].GetProperty("payload").GetProperty("value").GetDecimal());

        var byAlias = (await GetAsync($"{ByAlias}&include=demo,other")).GetProperty("instruments")[0].GetProperty("enrichments");
        Assert.Equal([TypeName, "other"], byAlias.EnumerateObject().Select(type => type.Name));
    }

    [Fact]
    public async Task Type_without_content_is_an_empty_list_and_without_authorization_is_left_out()
    {
        await ReceiveAsync(Item(1, type: "restricted", instruments: _instrumentId.ToString()));

        var enrichments = (await GetAsync($"{ById}?include=demo,restricted")).GetProperty("enrichments");

        Assert.Equal(0, enrichments.GetProperty(TypeName).GetArrayLength());
        Assert.False(enrichments.TryGetProperty("restricted", out _));
    }

    [Fact]
    public async Task Asterisk_brings_every_facet_the_audience_may_read()
    {
        await ReceiveAsync(Item(1, instruments: _instrumentId.ToString()));

        var enrichments = (await GetAsync($"{ById}?include=*")).GetProperty("enrichments");

        Assert.Equal([TypeName, "other"], enrichments.EnumerateObject().Select(type => type.Name));
        Assert.Equal(1, enrichments.GetProperty(TypeName).GetArrayLength());
    }

    [Theory]
    [InlineData("include=unknown")]
    [InlineData("include=demo,unknown")]
    [InlineData("include=instrumentAttributes")]
    [InlineData("include=,")]
    [InlineData("include=*,demo")]
    [InlineData("include=*&asOf=2026-09-01")]
    [InlineData("include=demo&asOf=2026-09-01")]
    public async Task Invalid_include_is_a_bad_request_on_both_routes(string query)
    {
        foreach (var url in new[] { $"{ById}?{query}", $"{ByAlias}&{query}" })
        {
            using var response = await _client.GetAsync(url);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(problem.GetProperty("errors").TryGetProperty("include", out _));
        }
    }

    [Fact]
    public async Task Fields_are_the_same_with_and_without_include_in_both_layouts()
    {
        await ReceiveAsync(Item(1, instruments: _instrumentId.ToString()));

        foreach (var mediaType in new[] { FieldLayouts.NestedMediaType, FieldLayouts.FlatMediaType })
        {
            var plain = await GetAsync(ById, mediaType);
            var included = await GetAsync($"{ById}?include=demo", mediaType);

            Assert.False(plain.TryGetProperty("enrichments", out _));
            Assert.Equal(plain.GetProperty("fields").GetRawText(), included.GetProperty("fields").GetRawText());
            Assert.Equal(1, included.GetProperty("enrichments").GetProperty(TypeName).GetArrayLength());
        }
    }

    [Fact]
    public async Task Without_the_enrichment_schema_there_is_just_no_content()
    {
        await using (var command = DataSource.CreateCommand("DROP TABLE enrichment_read"))
            await command.ExecuteNonQueryAsync();

        Assert.Equal(0, (await GetAsync($"{ById}?include=demo")).GetProperty("enrichments").GetProperty(TypeName).GetArrayLength());
    }

    private async Task<JsonElement> GetAsync(string url, string mediaType = FieldLayouts.NestedMediaType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(mediaType));
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
    }
}
