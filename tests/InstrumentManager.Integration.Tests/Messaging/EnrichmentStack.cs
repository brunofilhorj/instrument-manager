using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Admin.Api;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Enrichment;
using InstrumentManager.Enrichment.Pipeline;
using InstrumentManager.Integration.Tests.RegistryClient;
using InstrumentManager.Landing;
using InstrumentManager.Master;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer;
using InstrumentManager.Quality;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Query.Api;
using InstrumentManager.Registry.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Every host as in the compose, with all their background services, one database, Kafka and the real Registry. What
/// the tests configure goes through the Admin API, and what they send goes through the topic or the inbox folder.
/// </summary>
internal sealed class EnrichmentStack : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(40);

    private readonly TemporaryDirectory _files = new();
    private readonly string _connectionString;
    private readonly KafkaOptions _kafka;
    private readonly WebHost<RegistryStore> _admin;
    private readonly WebHost<IssueStore> _quality;
    private readonly WebHost<EnrichmentPipeline> _enrichment;
    private readonly WebHost<Program> _query;
    private readonly List<IHost> _workers = [];

    private EnrichmentStack(string connectionString, KafkaOptions kafka)
    {
        _connectionString = connectionString;
        _kafka = kafka;
        _admin = new(Settings("Admin", AdminServiceCollectionExtensions.ConnectionStringName, registry: false), null);
        _quality = new(Settings("Quality", QualityServiceCollectionExtensions.ConnectionStringName), RegistryApi);
        _enrichment = new(Settings("Enrichment", EnrichmentHostExtensions.ConnectionStringName), RegistryApi);
        _query = new(Settings("Query", QueryServiceCollectionExtensions.ConnectionStringName), RegistryApi);
    }

    public HttpClient Admin { get; private set; } = null!;

    public HttpClient Approver { get; private set; } = null!;

    public HttpClient Curator { get; private set; } = null!;

    public HttpClient Reader { get; private set; } = null!;

    private string InboxPath => Path.Combine(_files.Path, "inbox");

    public static async Task<EnrichmentStack> StartAsync(string connectionString, KafkaOptions kafka)
    {
        var stack = new EnrichmentStack(connectionString, kafka);
        await stack.StartAsync();
        return stack;
    }

    private async Task StartAsync()
    {
        Directory.CreateDirectory(InboxPath);
        Admin = ApiAuth.CreateAuthenticatedClient(_admin, LocalUsers.Admin);
        Approver = ApiAuth.CreateAuthenticatedClient(_admin, LocalUsers.Approver);

        // The Master waits for the schemas of the other two.
        await StartWorkerAsync("Landing", builder => builder.Services.AddLanding(builder.Configuration));
        await StartWorkerAsync("Normalizer", builder => builder.Services.AddNormalizer(builder.Configuration));
        await StartWorkerAsync("Master", builder => builder.Services.AddMaster(builder.Configuration));
        Curator = ApiAuth.CreateAuthenticatedClient(_quality, LocalUsers.Curator);
        _ = _enrichment.Services;
        Reader = ApiAuth.CreateAuthenticatedClient(_query, LocalUsers.Reader);
    }

    public Task AddToInboxAsync(string fileName)
    {
        // The Landing must not read half a file.
        var partial = Path.Combine(_files.Path, fileName);
        File.Copy(InoaSamples.PathOf(fileName), partial);
        File.Move(partial, Path.Combine(InboxPath, fileName));
        return Task.CompletedTask;
    }

    /// <summary>Publishes in the generic topic, which is all a source has to do.</summary>
    public async Task SendAsync(params EnrichmentSubmission[] items)
    {
        var producer = _enrichment.Services.GetRequiredService<IEventProducer<EnrichmentSubmission>>();
        foreach (var item in items)
        {
            var key = $"{item.SourceId}:{item.Type}:{item.ItemKey}";
            await producer.ProduceAsync(
                Topics.EnrichmentInbound,
                key,
                new EventEnvelope<EnrichmentSubmission>(
                    Guid.CreateVersion7().ToString(), EventTypes.EnrichmentSubmitted, 1, key, DateTimeOffset.UtcNow, null, null, item),
                CancellationToken.None);
        }
    }

    /// <summary>Proposed by one person and approved by another, as on the screen.</summary>
    public async Task ActivateAsync(string kind, string key, JsonElement content)
    {
        var draft = await PostAsync(Admin, $"/registry/items/{kind}/{key}/versions", new { content, reason = "Test." }, HttpStatusCode.Created);
        var versionId = draft.GetProperty("versionId").GetString();
        await PostAsync(Admin, $"/registry/versions/{versionId}/submit", new { });
        var active = await PostAsync(Approver, $"/registry/versions/{versionId}/approve", new { reason = "Ok." });
        Assert.Equal("Active", active.GetProperty("status").GetString());
    }

    /// <summary>The hosts reload the configuration on their own, after the event.</summary>
    public Task WaitForConfigurationAsync<T>(string key, int version)
        where T : class =>
        WaitUntilAsync(
            () => Task.FromResult(Collections<T>().All(collection => collection.Find(key)?.Version >= version)),
            $"{typeof(T).Name} {key} version {version} in every host");

    private IEnumerable<IRegistryCollection<T>> Collections<T>()
        where T : class =>
        _workers.Select(worker => worker.Services)
            .Concat([_enrichment.Services, _query.Services])
            .Select(services => services.GetService<IRegistryCollection<T>>())
            .OfType<IRegistryCollection<T>>();

    public async Task<JsonElement> InstrumentAsync(string code, string query = "", string idType = "TICKER")
    {
        using var response = await Reader.GetAsync($"/instruments/by-alias?idType={idType}&idValue={code}{query}");
        if (response.StatusCode is HttpStatusCode.NotFound)
            return default;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return Assert.Single(body.GetProperty("instruments").EnumerateArray());
    }

    public Task WaitForInstrumentAsync(string ticker) =>
        WaitUntilAsync(async () => (await InstrumentAsync(ticker)).ValueKind is JsonValueKind.Object, $"instrument {ticker}");

    /// <summary>The payloads of a type in the answer of the Query API.</summary>
    public async Task<IReadOnlyList<JsonElement>> EnrichmentsAsync(string ticker, string type) =>
        (await InstrumentAsync(ticker, $"&include={type}")).GetProperty("enrichments").GetProperty(type)
            .EnumerateArray().Select(item => item.GetProperty("payload")).ToArray();

    public async Task<IReadOnlyList<JsonElement>> OpenIssuesAsync(DqCategory category)
    {
        var issues = await Curator.GetFromJsonAsync<JsonElement>($"/issues?status=Open&category={category}");
        return issues.EnumerateArray().ToArray();
    }

    public static async Task<JsonElement> PostAsync(
        HttpClient client, string path, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{path}: {(int)response.StatusCode} {text}");
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    public static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Timed out waiting for {what}.");
            await Task.Delay(100);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in new[] { Admin, Approver, Curator, Reader })
            client?.Dispose();
        await Task.WhenAll(_workers.Select(worker => worker.StopAsync()));
        _workers.ForEach(worker => worker.Dispose());
        await _query.DisposeAsync();
        await _enrichment.DisposeAsync();
        await _quality.DisposeAsync();
        await _admin.DisposeAsync();
        _files.Dispose();
    }

    private async Task StartWorkerAsync(string name, Action<HostApplicationBuilder> add)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(Settings(name, name));
        builder.Services.AddSingleton(_ => RegistryApi());
        add(builder);
        var host = builder.Build();
        _workers.Add(host);
        await host.StartAsync();
    }

    private RegistryApiClient RegistryApi() => new(ApiAuth.CreateAuthenticatedClient(_admin, LocalUsers.Admin));

    private Dictionary<string, string?> Settings(string host, string connectionStringName, bool registry = true) => new()
    {
        [$"ConnectionStrings:{connectionStringName}"] = _connectionString,
        [$"{host}:StoragePath"] = Path.Combine(_files.Path, "raw"),
        [$"{host}:CandidateTransport"] = "Kafka",
        [$"{host}:Kafka:Enabled"] = "true",
        [$"{host}:Kafka:BootstrapServers"] = _kafka.BootstrapServers,
        [$"{host}:Kafka:SchemaRegistryUrl"] = _kafka.SchemaRegistryUrl,
        [$"{host}:Registry:BaseAddress"] = registry ? "http://admin-api.test/" : "",
        [$"{host}:Registry:LocalCopyDirectory"] = Path.Combine(_files.Path, "registry", host),
        ["Landing:Sources:inoa:Directory"] = InboxPath,
        ["Landing:Sources:inoa:Format"] = "inoa.json",
    };

    private sealed class WebHost<TEntryPoint>(Dictionary<string, string?> settings, Func<RegistryApiClient>? registry)
        : WebApplicationFactory<TEntryPoint>
        where TEntryPoint : class
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(AuthServiceCollectionExtensions.LocalEnvironment);
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
            if (registry is not null)
                builder.ConfigureTestServices(services => services.AddSingleton(_ => registry()));
        }
    }
}
