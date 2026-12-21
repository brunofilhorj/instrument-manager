using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using InstrumentManager.Auth;
using InstrumentManager.Integration.Tests.Quality;
using InstrumentManager.Integration.Tests.Registry;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// T-27, critério 8.3: sem credencial é 401, sem papel é 403, e audiência partner não entra nas APIs internas.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class AuthApiTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Query_admin_and_quality_reject_missing_credentials()
    {
        var connection = await postgres.CreateIsolatedDatabaseAsync();
        await using var query = new QueryApiFactory(connection);
        await using var admin = new AdminApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await using var quality = new QualityApiFactory(await postgres.CreateIsolatedDatabaseAsync());

        using var queryResponse = await query.CreateAnonymousClient().GetAsync("/instruments/by-alias?idType=TICKER&idValue=ENBR3");
        using var adminResponse = await admin.CreateAnonymousClient().GetAsync("/registry/items");
        using var qualityResponse = await quality.CreateAnonymousClient().GetAsync("/issues");

        Assert.Equal(HttpStatusCode.Unauthorized, queryResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, qualityResponse.StatusCode);
    }

    [Fact]
    public async Task Curator_without_approver_cannot_approve_and_reader_cannot_decide()
    {
        await using var admin = new AdminApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await using var quality = new QualityApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        using var curatorOnAdmin = admin.CreateClientFor(LocalUsers.Curator);
        using var readerOnQuality = quality.CreateClientFor(LocalUsers.Reader);

        using var approve = await curatorOnAdmin.PostAsJsonAsync(
            $"/registry/versions/{Guid.CreateVersion7()}/approve", new { reason = "Não." });
        using var decide = await readerOnQuality.PostAsJsonAsync(
            $"/issues/{Guid.CreateVersion7()}/decide", new { claimId = "a" });

        Assert.Equal(HttpStatusCode.Forbidden, approve.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, decide.StatusCode);
    }

    [Fact]
    public async Task Partner_audience_cannot_call_the_internal_apis()
    {
        var connection = await postgres.CreateIsolatedDatabaseAsync();
        await using var query = new QueryApiFactory(connection);
        await using var admin = new AdminApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await using var quality = new QualityApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        using var queryPartner = query.CreateClientFor(LocalUsers.Partner);
        using var adminPartner = admin.CreateClientFor(LocalUsers.Partner);
        using var qualityPartner = quality.CreateClientFor(LocalUsers.Partner);

        using var queryResponse = await queryPartner.GetAsync("/instruments/by-alias?idType=TICKER&idValue=ENBR3");
        using var adminResponse = await adminPartner.GetAsync("/registry/items");
        using var qualityResponse = await qualityPartner.GetAsync("/issues");

        Assert.Equal(HttpStatusCode.Forbidden, queryResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, qualityResponse.StatusCode);
    }

    [Fact]
    public async Task Local_token_endpoint_issues_a_reader_token_that_the_query_api_accepts()
    {
        await using var query = new QueryApiFactory(postgres.ConnectionString);
        using var anonymous = query.CreateAnonymousClient();
        var token = await ApiAuth.RequestTokenAsync(anonymous, LocalUsers.Reader);
        anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await anonymous.GetAsync("/instruments/by-alias?idType=TICKER&idValue=NOPE3");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
