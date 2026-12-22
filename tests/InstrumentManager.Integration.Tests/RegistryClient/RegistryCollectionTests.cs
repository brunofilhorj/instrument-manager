using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;
using Microsoft.Extensions.Logging.Abstractions;

namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>T-03 da Fase 2.1: a coleção de perfis lista, guarda cópia, completa a lista depois e aceita item novo.</summary>
public sealed class RegistryCollectionTests : IDisposable
{
    private readonly TemporaryDirectory _localCopies = new();
    private readonly StubItems _api = new();

    public void Dispose() => _localCopies.Dispose();

    [Fact]
    public async Task Load_brings_every_active_profile_of_the_registry()
    {
        _api.Items["inoa"] = Version(4, "inoa");
        _api.Items["parceiro"] = Version(2, "parceiro");
        using var profiles = Collection();

        await profiles.LoadAsync(CancellationToken.None);

        Assert.True(profiles.IsComplete);
        Assert.Equal((RegistryConfigOrigin.Registry, 4), (profiles.Find("inoa")!.Origin, profiles.Find("inoa")!.Version));
        Assert.Equal((RegistryConfigOrigin.Registry, 2), (profiles.Find("PARCEIRO")!.Origin, profiles.Find("PARCEIRO")!.Version));
        Assert.Equal(["inoa", "nelogica", "parceiro"], profiles.All.Select(config => config.Current.SourceId));
        Assert.Null(profiles.Find("desconhecida"));
    }

    [Fact]
    public async Task Registry_down_uses_local_copies_and_the_retry_completes_the_list()
    {
        _api.Items["parceiro"] = Version(2, "parceiro");
        using (var before = Collection())
            await before.LoadAsync(CancellationToken.None);

        _api.IsDown = true;
        using var profiles = Collection();
        using var catalog = new RegistryConfigCatalog([], NullLogger<RegistryConfigCatalog>.Instance, [profiles]);
        await catalog.LoadAllAsync(CancellationToken.None);

        Assert.Equal(RegistryConfigOrigin.LocalCopy, profiles.Find("parceiro")!.Origin);
        Assert.Equal(RegistryConfigOrigin.CodeDefault, profiles.Find("inoa")!.Origin);
        Assert.True(catalog.HasFallbacks);

        _api.IsDown = false;
        _api.Items["inoa"] = Version(1, "inoa");
        _api.Items["nelogica"] = Version(1, "nelogica");
        _api.Items["nova"] = Version(1, "nova");
        await catalog.RetryFallbacksAsync(CancellationToken.None);

        Assert.False(catalog.HasFallbacks);
        Assert.All(profiles.All, config => Assert.Equal(RegistryConfigOrigin.Registry, config.Origin));
        Assert.NotNull(profiles.Find("nova"));
    }

    [Fact]
    public async Task Published_profile_of_a_new_source_joins_the_collection_and_invalid_content_does_not()
    {
        _api.IsDown = true;
        using var profiles = Collection();
        using var catalog = new RegistryConfigCatalog([], NullLogger<RegistryConfigCatalog>.Instance, [profiles]);
        await catalog.LoadAllAsync(CancellationToken.None);

        var invalid = new RegistryActiveVersion(1, JsonSerializer.SerializeToElement(new { sourceId = "", canCreateInstruments = false, targets = Array.Empty<object>() }));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            catalog.ApplyAsync(RegistryItemKey.ForSourceProfile("nova"), invalid, CancellationToken.None));
        Assert.Null(profiles.Find("nova"));

        await catalog.ApplyAsync(RegistryItemKey.ForSourceProfile("nova"), Version(3, "nova"), CancellationToken.None);
        await catalog.ApplyAsync(RegistryItemKey.ForSourceProfile("nova"), Version(2, "nova"), CancellationToken.None);
        await catalog.ApplyAsync(RegistryItemKey.ForPolicy("CurationSla"), Version(9, "outra"), CancellationToken.None);

        Assert.Equal((RegistryConfigOrigin.Registry, 3), (profiles.Find("nova")!.Origin, profiles.Find("nova")!.Version));
        Assert.Equal(3, profiles.All.Count);
        Assert.Contains(catalog.Entries, entry => entry.Key == RegistryItemKey.ForSourceProfile("nova"));
    }

    private RegistryCollection<SourceProfile> Collection() =>
        new(
            RegistryItems.SourceProfiles("Local"),
            new RegistryApiClient(new HttpClient(_api, disposeHandler: false) { BaseAddress = new Uri("http://admin-api.test/") }),
            new RegistryLocalCopy(_localCopies.Path, NullLogger<RegistryLocalCopy>.Instance),
            NullLoggerFactory.Instance);

    private static RegistryActiveVersion Version(int number, string sourceId) =>
        new(number, JsonSerializer.SerializeToElement(
            new SourceProfile(sourceId, canCreateInstruments: false, targets: []), RegistryContent.Options));

    private sealed class StubItems : HttpMessageHandler
    {
        public Dictionary<string, RegistryActiveVersion> Items { get; } = [];

        public bool IsDown { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (IsDown)
                throw new HttpRequestException("Connection refused (stub).");

            var segments = request.RequestUri!.Segments;
            if (request.RequestUri.AbsolutePath == "/registry/items")
            {
                var listed = Items.Select(item => new { kind = "SourceProfile", key = item.Key, activeVersion = (int?)item.Value.Version })
                    .Append(new { kind = "SourceProfile", key = "rascunho", activeVersion = (int?)null })
                    .Append(new { kind = "CurationSla", key = "default", activeVersion = (int?)1 });
                return Respond(JsonContent.Create(listed));
            }

            return Items.TryGetValue(segments[^2].TrimEnd('/'), out var version)
                ? Respond(JsonContent.Create(version, options: RegistryContent.Options))
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static Task<HttpResponseMessage> Respond(HttpContent content) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }
}
