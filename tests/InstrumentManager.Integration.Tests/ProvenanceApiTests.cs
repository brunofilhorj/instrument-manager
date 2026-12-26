using System.Net;
using System.Text.Json;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Master.Provenance;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary><c>GET /instruments/{id}/provenance</c> of the Master, which the instrument page of the Admin.Web reads.</summary>
[Collection(PostgresCollection.Name)]
public sealed class ProvenanceApiTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset FirstAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private string _connectionString = null!;
    private MasterTestBed _master = null!;
    private MasterApiFactory _api = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _master = new MasterTestBed(_connectionString);
        await _master.EnsureSchemaAsync();
        _api = new MasterApiFactory(_connectionString);
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Field_brings_the_value_in_force_the_previous_ones_and_the_claims_that_won()
    {
        var instrumentId = await NewStockAsync("PROV3");
        await _master.ApplyAsync(instrumentId, FirstAt, ("name", "Old name"));
        await _master.ApplyAsync(instrumentId, FirstAt.AddDays(1), ("name", "New name"));

        var name = Field(await GetAsync(instrumentId), "name");

        var history = name.GetProperty("history").EnumerateArray().ToArray();
        Assert.Equal(["New name", "Old name"], history.Select(value => value.GetProperty("value").GetString()));
        Assert.Equal(JsonValueKind.Null, history[0].GetProperty("validTo").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, history[1].GetProperty("validTo").ValueKind);
        Assert.Equal(2, name.GetProperty("claimCount").GetInt64());
        var winner = name.GetProperty("claims").EnumerateArray()
            .Single(claim => claim.GetProperty("claimId").GetGuid() == history[0].GetProperty("winningClaimId").GetGuid());
        Assert.Equal("New name", winner.GetProperty("value").GetString());
        Assert.Equal(MasterTestBed.Inoa, winner.GetProperty("sourceId").GetString());
        Assert.Equal("batch-test-bed", winner.GetProperty("batchId").GetString());
    }

    [Fact]
    public async Task Claims_are_limited_per_path_but_the_winner_stays()
    {
        var instrumentId = await NewStockAsync("MANY3");
        const int observations = ProvenanceStore.ClaimsPerPath + 5;
        for (var day = 0; day < observations; day++)
            await _master.ApplyAsync(instrumentId, FirstAt.AddDays(day), ("name", "Same name"));

        var name = Field(await GetAsync(instrumentId), "name");

        var claims = name.GetProperty("claims").EnumerateArray().Select(claim => claim.GetProperty("claimId").GetGuid()).ToArray();
        Assert.Equal(observations, name.GetProperty("claimCount").GetInt64());
        Assert.InRange(claims.Length, ProvenanceStore.ClaimsPerPath, ProvenanceStore.ClaimsPerPath + 1);
        Assert.Contains(name.GetProperty("history")[0].GetProperty("winningClaimId").GetGuid(), claims);
    }

    [Fact]
    public async Task Shadow_claims_are_left_out_for_the_reader()
    {
        var instrumentId = await NewStockAsync("SHAD3");
        await _master.ApplyAsync(instrumentId, FirstAt, ("name", "Active name"));
        await _master.ApplyAsync(
            instrumentId,
            FirstAt.AddMinutes(1),
            "shadow-test",
            [new CandidateClaim("name", JsonSerializer.SerializeToElement("Shadow name"), null, null, "Shadow")]);

        var forAdmin = Field(await GetAsync(instrumentId), "name");
        var forReader = Field(await GetAsync(instrumentId, LocalUsers.Reader), "name");

        Assert.Equal(["Shadow", "Active"], forAdmin.GetProperty("claims").EnumerateArray().Select(claim => claim.GetProperty("mode").GetString()));
        Assert.Equal("Active", Assert.Single(forReader.GetProperty("claims").EnumerateArray()).GetProperty("mode").GetString());
        Assert.Equal(1, forReader.GetProperty("claimCount").GetInt64());
    }

    [Fact]
    public async Task Security_lists_the_other_lines_of_the_paper()
    {
        var cash = await NewStockAsync("ENBR3");
        var oddLot = await NewStockAsync("ENBR3F");
        await NewStockAsync("OTHR3");
        await ShareSecurityAsync("BRENBRACNOR2", cash, oddLot);

        var body = await GetAsync(cash);

        var security = body.GetProperty("security");
        Assert.Equal("BRENBRACNOR2", security.GetProperty("isin").GetString());
        var other = Assert.Single(security.GetProperty("otherInstruments").EnumerateArray());
        Assert.Equal(oddLot, other.GetProperty("instrumentId").GetGuid());
        Assert.Equal("ENBR3F", Assert.Single(other.GetProperty("tickers").EnumerateArray()).GetString());
        Assert.Equal("ENBR3", Assert.Single(body.GetProperty("aliases").EnumerateArray()).GetProperty("idValue").GetString());
    }

    [Theory]
    [InlineData(LocalUsers.Reader, HttpStatusCode.NotFound)]
    [InlineData(LocalUsers.Curator, HttpStatusCode.NotFound)]
    [InlineData(LocalUsers.Approver, HttpStatusCode.NotFound)]
    [InlineData(LocalUsers.Partner, HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    public async Task Any_internal_role_reads_it(string? user, HttpStatusCode expected)
    {
        using var client = user is null ? _api.CreateAnonymousClient() : _api.CreateClientFor(user);

        using var response = await client.GetAsync($"/instruments/{Guid.CreateVersion7()}/provenance");

        Assert.Equal(expected, response.StatusCode);
    }

    private Task<Guid> NewStockAsync(string ticker) =>
        _master.NewInstrumentAsync(InstrumentKind.Equity, ticker, (IdentifierType.TICKER, ticker));

    private async Task<JsonElement> GetAsync(Guid instrumentId, string user = LocalUsers.Admin)
    {
        using var client = _api.CreateClientFor(user);
        using var response = await client.GetAsync($"/instruments/{instrumentId}/provenance");
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {content}");
        return JsonSerializer.Deserialize<JsonElement>(content);
    }

    private static JsonElement Field(JsonElement provenance, string path) =>
        provenance.GetProperty("fields").EnumerateArray().Single(field => field.GetProperty("path").GetString() == path);

    private async Task ShareSecurityAsync(string isin, params Guid[] instrumentIds)
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await using var command = dataSource.CreateCommand(
            """
            WITH paper AS (
                INSERT INTO security (security_id, isin, issuer_id)
                VALUES (gen_random_uuid(), @isin, gen_random_uuid())
                RETURNING security_id
            )
            UPDATE instrument SET security_id = paper.security_id
            FROM paper
            WHERE instrument_id = ANY(@instrument_ids)
            """);
        command.Parameters.AddWithValue("isin", isin);
        command.Parameters.AddWithValue("instrument_ids", instrumentIds);
        await command.ExecuteNonQueryAsync();
    }
}
