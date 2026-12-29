using System.Net;
using System.Text.Json;
using InstrumentManager.Api;
using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Integration.Tests.RegistryClient;
using InstrumentManager.Messaging;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Worker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Integration.Tests;

/// <summary>As duas aplicações .NET implantadas, cada uma com vários módulos no mesmo processo.</summary>
[Collection(PostgresCollection.Name)]
public sealed class ApplicationsTests(PostgresFixture postgres)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task File_landed_in_the_worker_is_served_by_the_api()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        using var directory = new TemporaryDirectory();
        var inbox = Directory.CreateDirectory(Path.Combine(directory.Path, "inbox")).FullName;
        File.Copy(InoaSamples.PathOf("cdb-cdbr260086u.json"), Path.Combine(inbox, "cdb.json"));

        await using var worker = new WorkerApplication(connectionString, directory.Path, inbox);
        await using var api = new ApiApplication(connectionString, directory.Path);
        using var probe = worker.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(probe, "/health"));

        using var reader = ApiAuth.CreateAuthenticatedClient(api, LocalUsers.Reader);
        var instrumentId = await WaitForInstrumentAsync(reader, "CDBR260086U");

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(reader, $"/instruments/{instrumentId}/provenance"));
    }

    [Fact]
    public async Task Api_serves_every_module_and_keeps_their_roles()
    {
        using var directory = new TemporaryDirectory();
        await using var api = new ApiApplication(await postgres.CreateIsolatedDatabaseAsync(), directory.Path);
        using var admin = ApiAuth.CreateAuthenticatedClient(api, LocalUsers.Admin);
        using var curator = ApiAuth.CreateAuthenticatedClient(api, LocalUsers.Curator);
        using var anonymous = ApiAuth.CreateAnonymousClient(api);

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(admin, "/registry/items"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(admin, "/events"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(curator, "/issues"));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(admin, "/issues"));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(curator, "/registry/items"));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(anonymous, "/instruments"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(anonymous, "/health"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(anonymous, "/health/live"));

        using var document = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        foreach (var path in new[] { "/instruments", "/instruments/{instrumentId}/provenance", "/issues", "/registry/items" })
        {
            var operation = paths.GetProperty(path).GetProperty("get");
            Assert.Single(operation.GetProperty("security").EnumerateArray());
        }
    }

    [Fact]
    public async Task Api_reads_the_registry_of_its_own_process_on_startup()
    {
        using var directory = new TemporaryDirectory();
        await using var api = new ApiApplication(await postgres.CreateIsolatedDatabaseAsync(), directory.Path);
        _ = api.Server;

        Assert.False(api.Services.GetRequiredService<RegistryConfigCatalog>().HasFallbacks);
    }

    /// <summary>Consumidor repetido trabalharia dobrado; consumidor perdido pararia um módulo em silêncio.</summary>
    [Fact]
    public void Worker_has_one_consumer_per_module_and_one_registry_reload()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Local" });
        foreach (var (key, value) in KafkaSettings())
            builder.Configuration[key] = value;

        builder.Services.AddWorkerModules(builder.Configuration, builder.Environment);

        Assert.Equal(
            [
                $"{Topics.Admin} registry-client",
                $"{Topics.Dq} im.enrichment.dq",
                $"{Topics.Dq} im.master.dq",
                $"{Topics.Dq} im.normalizer.dq",
                $"{Topics.EnrichmentInbound} im.landing.enrichment",
                $"{Topics.EnrichmentReceived} im.enrichment.received",
                $"{Topics.InstrumentCandidate} im.master.candidate",
            ],
            ConsumersOf(builder.Services));
    }

    [Fact]
    public void Api_has_one_consumer_per_module_and_one_registry_reload()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Local" });
        foreach (var (key, value) in KafkaSettings())
            builder.Configuration[key] = value;
        builder.Configuration["Authentication:Local:SigningKey"] = "local-only-instrument-manager-hmac-key";

        builder.Services.AddApiModules(builder.Configuration, builder.Environment);

        var consumers = ConsumersOf(builder.Services);
        Assert.Single(consumers, consumer => consumer == $"{Topics.Admin} registry-client");
        Assert.Single(consumers, consumer => consumer == $"{Topics.Dq} im.quality.dq");
        Assert.Equal(consumers.Distinct(), consumers);
    }

    private static Dictionary<string, string?> KafkaSettings() => new()
    {
        ["ConnectionStrings:InstrumentManager"] = "Host=localhost",
        ["Shared:StoragePath"] = "raw",
        ["Shared:CandidateTransport"] = "Kafka",
        ["Shared:Kafka:Enabled"] = "true",
        ["Shared:Kafka:BootstrapServers"] = "localhost:1",
        ["Shared:Registry:BaseAddress"] = "http://api.test/",
        ["Shared:Registry:LocalCopyDirectory"] = "registry",
    };

    /// <summary>Tópico e grupo. O grupo do Registry ganha um sufixo novo a cada subida, fora da comparação.</summary>
    private static string[] ConsumersOf(IServiceCollection services) =>
        services
            .Where(service => service.ServiceType == typeof(KafkaConsumerOptions))
            .Select(service => (KafkaConsumerOptions)service.ImplementationInstance!)
            .Select(options => $"{options.Topic} {(options.Topic == Topics.Admin && options.GroupId.StartsWith("registry-client.", StringComparison.Ordinal) ? "registry-client" : options.GroupId)}")
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static void Configure(IWebHostBuilder builder, string connectionString, string directory)
    {
        builder.UseEnvironment(AuthServiceCollectionExtensions.LocalEnvironment);
        builder.UseSetting("ConnectionStrings:InstrumentManager", connectionString);
        builder.UseSetting("Shared:StoragePath", Path.Combine(directory, "raw"));
        builder.UseSetting("Shared:Registry:LocalCopyDirectory", Path.Combine(directory, "registry"));
    }

    private static async Task<string> WaitForInstrumentAsync(HttpClient client, string cetipCode)
    {
        var deadline = DateTimeOffset.UtcNow + Timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var response = await client.GetAsync($"/instruments/by-alias?idType=CETIP_CODE&idValue={cetipCode}");
            if (response.StatusCode == HttpStatusCode.OK)
            {
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return body.RootElement.GetProperty("instruments")[0].GetProperty("instrumentId").GetString()!;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        throw new TimeoutException($"{cetipCode} did not reach the API.");
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        return response.StatusCode;
    }

    private sealed class ApiApplication(string connectionString, string directory) : WebApplicationFactory<InProcessRegistryReader>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => Configure(builder, connectionString, directory);
    }

    /// <summary>Sem a API no ar: os módulos usam os padrões do código.</summary>
    private sealed class WorkerApplication(string connectionString, string directory, string inbox) : WebApplicationFactory<WorkerAssembly>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Configure(builder, connectionString, directory);
            builder.UseSetting("Shared:Registry:BaseAddress", "");
            builder.UseSetting("Landing:Sources:inoa:Directory", inbox);
            builder.UseSetting("Landing:Sources:inoa:Format", InoaFormats.Json);
        }
    }
}
