using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using InstrumentManager.Auth;
using InstrumentManager.Integration.Tests.Quality;
using InstrumentManager.Integration.Tests.Registry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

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
        await new MasterTestBed(postgres.ConnectionString).EnsureSchemaAsync();
        await using var query = new QueryApiFactory(postgres.ConnectionString);
        using var anonymous = query.CreateAnonymousClient();
        var token = await ApiAuth.RequestTokenAsync(anonymous, LocalUsers.Reader);
        anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await anonymous.GetAsync("/instruments/by-alias?idType=TICKER&idValue=NOPE3");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>O access token do Cognito não tem <c>aud</c>: traz <c>client_id</c> e os papéis em <c>cognito:groups</c>.</summary>
    [Theory]
    [InlineData("instrument-manager", HttpStatusCode.OK)]
    [InlineData("other-client", HttpStatusCode.Unauthorized)]
    public async Task Access_token_without_aud_is_accepted_only_for_the_expected_client_id(string clientId, HttpStatusCode expected)
    {
        await using var quality = new QualityApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        using var client = quality.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CognitoShapedToken(quality.Services, clientId));

        using var response = await client.GetAsync("/issues");

        Assert.Equal(expected, response.StatusCode);
    }

    /// <summary>O <c>client_id</c> certo não basta quando o token foi emitido para outra API ou é um id token.</summary>
    [Theory]
    [InlineData("instrument-manager", "access", HttpStatusCode.OK)]
    [InlineData("https://other-api.example", "access", HttpStatusCode.Unauthorized)]
    [InlineData("instrument-manager", "id", HttpStatusCode.Unauthorized)]
    public async Task Token_with_aud_is_accepted_only_as_an_access_token_for_this_api(
        string audience, string tokenUse, HttpStatusCode expected)
    {
        await using var quality = new QualityApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        using var client = quality.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", CognitoShapedToken(quality.Services, "instrument-manager", audience, tokenUse));

        using var response = await client.GetAsync("/issues");

        Assert.Equal(expected, response.StatusCode);
    }

    private static string CognitoShapedToken(
        IServiceProvider services, string clientId, string? audience = null, string tokenUse = "access")
    {
        var options = services.GetRequiredService<AuthenticationOptions>();
        var token = new JwtSecurityToken(
            issuer: options.Authority,
            audience: audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, "7f1c0a52-user"),
                new Claim("client_id", clientId),
                new Claim("token_use", tokenUse),
                new Claim("cognito:groups", AuthRoles.Curator),
                new Claim(AuthAudiences.ClaimType, AuthAudiences.Internal),
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                LocalTokenIssuer.SecurityKey(options.Local.SigningKey), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
