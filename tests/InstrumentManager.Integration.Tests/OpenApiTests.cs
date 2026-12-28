using System.Net;
using System.Text.Json;
using InstrumentManager.ApiDocs;
using InstrumentManager.Integration.Tests.Quality;
using InstrumentManager.Integration.Tests.Registry;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InstrumentManager.Integration.Tests;

/// <summary>No ambiente <c>Local</c>, cada host com API publica o documento OpenAPI, o Scalar e o Swagger UI sem credencial.</summary>
[Collection(PostgresCollection.Name)]
public sealed class OpenApiTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Query_api_publishes_its_document()
    {
        await using var factory = new QueryApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await AssertDocumentedAsync(factory, "/instruments/by-alias");
    }

    [Fact]
    public async Task Master_publishes_its_document()
    {
        await using var factory = new MasterApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await AssertDocumentedAsync(factory, "/instruments/{instrumentId}/provenance");
    }

    [Fact]
    public async Task Admin_api_publishes_its_document()
    {
        await using var factory = new AdminApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await AssertDocumentedAsync(factory, "/registry/versions/{versionId}/approve");
    }

    [Fact]
    public async Task Quality_publishes_its_document()
    {
        await using var factory = new QualityApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await AssertDocumentedAsync(factory, "/issues/{issueId}/decide");
    }

    [Fact]
    public async Task Local_token_without_a_json_body_is_a_bad_request()
    {
        await using var factory = new QueryApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        using var client = ApiAuth.CreateAnonymousClient(factory);

        using var response = await client.PostAsync("/local/token", content: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("Both", true, true)]
    [InlineData("scalar", true, false)]
    [InlineData("Swagger", false, true)]
    [InlineData("None", false, false)]
    public async Task Configuration_chooses_the_interfaces(string value, bool scalar, bool swagger)
    {
        await using var root = new QueryApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await using var factory = root.WithWebHostBuilder(builder => builder.UseSetting(ApiDocsExtensions.InterfaceKey, value));
        using var client = ApiAuth.CreateAnonymousClient(factory);

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/openapi/v1.json"));
        Assert.Equal(scalar, await StatusAsync(client, "/scalar/") == HttpStatusCode.OK);
        Assert.Equal(swagger, await StatusAsync(client, "/swagger/index.html") == HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("Redoc")]
    [InlineData("7")]
    public async Task Unknown_interface_stops_the_host(string value)
    {
        await using var root = new QueryApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        await using var factory = root.WithWebHostBuilder(builder => builder.UseSetting(ApiDocsExtensions.InterfaceKey, value));

        var error = Assert.Throws<InvalidOperationException>(() => factory.Server);

        Assert.Contains(ApiDocsExtensions.InterfaceKey, error.Message, StringComparison.Ordinal);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        return response.StatusCode;
    }

    private static async Task AssertDocumentedAsync<TEntry>(WebApplicationFactory<TEntry> factory, string path)
        where TEntry : class
    {
        using var client = ApiAuth.CreateAnonymousClient(factory);
        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths").EnumerateObject().Select(entry => entry.Name);
        Assert.Contains(path, paths);
        Assert.Equal("bearer", document.RootElement.GetProperty("components").GetProperty("securitySchemes")
            .GetProperty("Bearer").GetProperty("scheme").GetString());
        foreach (var operation in document.RootElement.GetProperty("paths").GetProperty(path).EnumerateObject())
            Assert.True(operation.Value.GetProperty("security")[0].TryGetProperty("Bearer", out _));
        var token = document.RootElement.GetProperty("paths").GetProperty("/local/token").GetProperty("post");
        Assert.False(token.TryGetProperty("security", out _));
        Assert.Equal("curator", token.GetProperty("requestBody").GetProperty("content").GetProperty("application/json")
            .GetProperty("examples").GetProperty("curator").GetProperty("value").GetProperty("user").GetString());

        await AssertInterfaceAsync(client);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/swagger/index.html"));
    }

    // O anúncio e o proxy público do Scalar vêm ligados por padrão; uma atualização do pacote não pode trazê-los de volta.
    private static async Task AssertInterfaceAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/scalar/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"showDeveloperTools\":\"never\"", page, StringComparison.Ordinal);
        Assert.Contains("\"proxyUrl\":\"\"", page, StringComparison.Ordinal);
        Assert.Contains("\"telemetry\":false", page, StringComparison.Ordinal);
        Assert.DoesNotContain("cdn.", page, StringComparison.Ordinal);
    }
}
