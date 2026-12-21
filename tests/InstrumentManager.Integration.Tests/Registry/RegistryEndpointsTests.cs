using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Admin.Api.Endpoints;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Auth;
using InstrumentManager.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace InstrumentManager.Integration.Tests.Registry;

/// <summary>Requisito 7.1: o Registry operável pela API, do propor ao aprovar, com a auditoria.</summary>
[Collection(PostgresCollection.Name)]
public sealed class RegistryEndpointsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string InoaItem = "/registry/items/SourceProfile/inoa";

    private AdminApiFactory _api = null!;
    private HttpClient _client = null!;
    private HttpClient _approver = null!;

    public async Task InitializeAsync()
    {
        _api = new AdminApiFactory(await postgres.CreateIsolatedDatabaseAsync());
        _client = _api.CreateClient();
        _approver = _api.CreateApproverClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _approver.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Propose_submit_and_approve_by_another_person_activates_the_version()
    {
        var draft = await ProposeInoaChangeAsync();
        var pending = await PostAsync($"/registry/versions/{draft.GetProperty("versionId")}/submit", new { });
        var active = await PostAsync(_approver, $"/registry/versions/{draft.GetProperty("versionId")}/approve", new { reason = "Ok." });

        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Equal("PendingApproval", pending.GetProperty("status").GetString());
        Assert.Equal("Active", active.GetProperty("status").GetString());
        Assert.Equal(2, active.GetProperty("version").GetInt32());
        Assert.Equal("admin", draft.GetProperty("author").GetString());
        Assert.Equal("approver", active.GetProperty("approver").GetString());
        var current = await GetAsync($"{InoaItem}/active");
        Assert.Equal(draft.GetProperty("versionId").GetGuid(), current.GetProperty("versionId").GetGuid());
        Assert.Equal("Shadow", current.GetProperty("content").GetProperty("targets")[1].GetProperty("mode").GetString());
    }

    [Fact]
    public async Task Audit_and_versions_show_the_whole_history_of_the_item()
    {
        var draft = await ProposeInoaChangeAsync();
        await PostAsync($"/registry/versions/{draft.GetProperty("versionId")}/submit", new { });
        await PostAsync(_approver, $"/registry/versions/{draft.GetProperty("versionId")}/reject", new { reason = "Cedo demais." });

        var versions = await GetAsync($"{InoaItem}/versions");
        var audit = await GetAsync($"{InoaItem}/audit");

        Assert.Equal(["Active", "Rejected"], versions.EnumerateArray().Select(version => version.GetProperty("status").GetString()));
        Assert.Equal(
            ["Seeded", "Proposed", "Submitted", "Rejected"],
            audit.EnumerateArray().Select(entry => entry.GetProperty("action").GetString()));
    }

    [Fact]
    public async Task Items_list_the_seeded_configuration_with_its_active_version()
    {
        var items = await GetAsync("/registry/items");

        Assert.Equal(5, items.GetArrayLength());
        Assert.All(items.EnumerateArray(), item => Assert.Equal(1, item.GetProperty("activeVersion").GetInt32()));
        Assert.Contains(items.EnumerateArray(), item =>
            item.GetProperty("kind").GetString() == "SourceProfile" && item.GetProperty("key").GetString() == KnownSources.Inoa);
        Assert.Contains(items.EnumerateArray(), item =>
            item.GetProperty("kind").GetString() == "SourceProfile" && item.GetProperty("key").GetString() == KnownSources.Nelogica);
    }

    [Fact]
    public async Task Author_approving_own_change_is_forbidden()
    {
        using var bothRoles = ClientWithRoles("admin", AuthRoles.Admin, AuthRoles.Approver);
        var proposal = RegistryTestBed.InoaProfileChange("admin");
        using var created = await bothRoles.PostAsJsonAsync(
            $"{InoaItem}/versions", new { content = Json(proposal.Content), reason = proposal.Reason });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = await BodyAsync(created);
        using var submitted = await bothRoles.PostAsJsonAsync($"/registry/versions/{draft.GetProperty("versionId")}/submit", new { });
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);

        using var response = await bothRoles.PostAsJsonAsync(
            $"/registry/versions/{draft.GetProperty("versionId")}/approve", new { reason = "Eu mesmo." });

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, RegistryError.FourEyesCode);
    }

    [Fact]
    public async Task Approving_a_draft_is_a_conflict()
    {
        var draft = await ProposeInoaChangeAsync();

        using var response = await _approver.PostAsJsonAsync(
            $"/registry/versions/{draft.GetProperty("versionId")}/approve", new { reason = "Cedo." });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, RegistryError.InvalidTransitionCode);
    }

    [Fact]
    public async Task Content_the_domain_rejects_is_a_bad_request()
    {
        using var response = await _client.PostAsJsonAsync(
            $"{InoaItem}/versions",
            new { content = Json("""{"sourceId":"nelogica","canCreateInstruments":false,"targets":[]}"""), reason = "Teste." });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, RegistryError.InvalidContentCode);
    }

    [Fact]
    public async Task Unknown_kind_is_a_validation_problem()
    {
        using var response = await _client.GetAsync("/registry/items/1/default/active");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_version_is_not_found()
    {
        using var response = await _client.PostAsJsonAsync($"/registry/versions/{Guid.CreateVersion7()}/submit", new { });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, RegistryError.VersionNotFoundCode);
    }

    private async Task<JsonElement> ProposeInoaChangeAsync()
    {
        var proposal = RegistryTestBed.InoaProfileChange("admin");
        using var response = await _client.PostAsJsonAsync(
            $"{InoaItem}/versions", new { content = Json(proposal.Content), reason = proposal.Reason });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await BodyAsync(response);
        Assert.Equal($"/registry/versions/{created.GetProperty("versionId").GetGuid()}", response.Headers.Location?.OriginalString);
        return created;
    }

    private Task<JsonElement> PostAsync(string path, object body) => PostAsync(_client, path, body);

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await BodyAsync(response);
    }

    private async Task<JsonElement> GetAsync(string path)
    {
        using var response = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await BodyAsync(response);
    }

    private HttpClient ClientWithRoles(string name, params string[] roles)
    {
        var token = _api.Services.GetRequiredService<LocalTokenIssuer>()
            .Issue(new LocalUser(name, roles, AuthAudiences.Internal))
            .AccessToken;
        var client = _api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await BodyAsync(response);
        Assert.Equal(code, problem.GetProperty(RegistryProblems.CodeExtension).GetString());
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        Json(await response.Content.ReadAsStringAsync());

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
