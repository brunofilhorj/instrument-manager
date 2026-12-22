using System.Diagnostics.Metrics;
using System.Text.Json;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>
/// T-13 da Fase 1 (requisito 3.4 e critério 3.6 para a biblioteca): o fallback Registry → última carregada →
/// padrão do código, a retentativa e a aplicação das versões publicadas, sem contêiner.
/// </summary>
public sealed class RegistryConfigFallbackTests : IDisposable
{
    private readonly TemporaryDirectory _localCopies = new();

    public void Dispose() => _localCopies.Dispose();

    [Fact]
    public async Task Registry_down_at_start_without_local_copy_uses_the_code_default()
    {
        using var config = ConfigFor(StubRegistryApi.Down());

        await config.LoadAsync(CancellationToken.None);

        Assert.Equal(RegistryConfigOrigin.CodeDefault, config.Origin);
        Assert.Null(config.Version);
        Assert.Same(RegistryDefaults.RetentionPolicy, config.Current);
    }

    [Fact]
    public async Task Registry_down_at_start_uses_the_last_version_loaded_before()
    {
        using (var before = ConfigFor(StubRegistryApi.Serving(Retention(version: 3, candidateInboxDays: 14))))
            await before.LoadAsync(CancellationToken.None);

        using var config = ConfigFor(StubRegistryApi.Down());
        await config.LoadAsync(CancellationToken.None);

        Assert.Equal(RegistryConfigOrigin.LocalCopy, config.Origin);
        Assert.Equal(3, config.Version);
        Assert.Equal(14, config.Current.CandidateInboxDays);
    }

    [Fact]
    public async Task Invalid_content_from_the_registry_is_not_used()
    {
        var invalid = new RegistryActiveVersion(2, JsonSerializer.SerializeToElement(new { candidateInboxDays = -1, outboxDays = 0, sources = Array.Empty<object>() }));
        using var config = ConfigFor(StubRegistryApi.Serving(invalid));

        await config.LoadAsync(CancellationToken.None);

        Assert.Equal(RegistryConfigOrigin.CodeDefault, config.Origin);
        Assert.Same(RegistryDefaults.RetentionPolicy, config.Current);
    }

    [Fact]
    public async Task Published_version_reloads_and_older_ones_are_ignored()
    {
        using var config = ConfigFor(StubRegistryApi.Serving(Retention(version: 2, candidateInboxDays: 10)));
        await config.LoadAsync(CancellationToken.None);

        await config.ApplyAsync(Retention(version: 3, candidateInboxDays: 14), CancellationToken.None);
        await config.ApplyAsync(Retention(version: 1, candidateInboxDays: 7), CancellationToken.None);

        Assert.Equal(RegistryConfigOrigin.Registry, config.Origin);
        Assert.Equal(3, config.Version);
        Assert.Equal(14, config.Current.CandidateInboxDays);
    }

    [Fact]
    public async Task Published_version_is_saved_as_the_local_copy()
    {
        using (var running = ConfigFor(StubRegistryApi.Down()))
        {
            await running.LoadAsync(CancellationToken.None);
            await running.ApplyAsync(Retention(version: 4, candidateInboxDays: 21), CancellationToken.None);
        }

        using var restarted = ConfigFor(StubRegistryApi.Down());
        await restarted.LoadAsync(CancellationToken.None);

        Assert.Equal(RegistryConfigOrigin.LocalCopy, restarted.Origin);
        Assert.Equal(21, restarted.Current.CandidateInboxDays);
    }

    [Fact]
    public async Task Invalid_published_version_fails_and_keeps_the_value_in_use()
    {
        using var config = ConfigFor(StubRegistryApi.Serving(Retention(version: 2, candidateInboxDays: 10)));
        await config.LoadAsync(CancellationToken.None);

        var invalid = new RegistryActiveVersion(3, JsonSerializer.SerializeToElement(new { candidateInboxDays = -1 }));
        await Assert.ThrowsAnyAsync<Exception>(() => config.ApplyAsync(invalid, CancellationToken.None));

        Assert.Equal(2, config.Version);
        Assert.Equal(10, config.Current.CandidateInboxDays);
    }

    [Fact]
    public async Task Observers_hear_each_new_version_once()
    {
        var observer = new RecordingObserver();
        using var config = ConfigFor(StubRegistryApi.Serving(Retention(version: 2, candidateInboxDays: 10)), observer);
        await config.LoadAsync(CancellationToken.None);

        await config.ApplyAsync(Retention(version: 3, candidateInboxDays: 14), CancellationToken.None);
        await config.ApplyAsync(Retention(version: 3, candidateInboxDays: 14), CancellationToken.None);
        await config.ApplyAsync(Retention(version: 1, candidateInboxDays: 7), CancellationToken.None);

        Assert.Equal([2, 3], observer.Changes.Select(change => change.Version));
        Assert.Equal([10, 14], observer.Changes.Select(change => change.Value.CandidateInboxDays));
        Assert.All(observer.Changes, change => Assert.Equal(RegistryItems.RetentionPolicy.Key, change.Key));
    }

    [Fact]
    public async Task A_failing_observer_does_not_undo_the_new_version()
    {
        var observer = new RecordingObserver();
        using var config = ConfigFor(StubRegistryApi.Down(), new FailingObserver(), observer);
        await config.LoadAsync(CancellationToken.None);

        await config.ApplyAsync(Retention(version: 4, candidateInboxDays: 21), CancellationToken.None);

        Assert.Equal(4, config.Version);
        Assert.Equal([4], observer.Changes.Select(change => change.Version));
    }

    [Fact]
    public async Task Retry_returns_to_the_registry_when_it_comes_back()
    {
        var api = StubRegistryApi.Down();
        using var config = ConfigFor(api);
        using var catalog = new RegistryConfigCatalog([config], NullLogger<RegistryConfigCatalog>.Instance);
        await catalog.LoadAllAsync(CancellationToken.None);

        api.Serve(Retention(version: 5, candidateInboxDays: 30));
        await catalog.RetryFallbacksAsync(CancellationToken.None);

        Assert.False(catalog.HasFallbacks);
        Assert.Equal(RegistryConfigOrigin.Registry, config.Origin);
        Assert.Equal(30, config.Current.CandidateInboxDays);
    }

    [Fact]
    public async Task Catalog_reports_the_origin_in_use_as_a_metric()
    {
        using var config = ConfigFor(StubRegistryApi.Down());
        using var catalog = new RegistryConfigCatalog([config], NullLogger<RegistryConfigCatalog>.Instance);
        await catalog.LoadAllAsync(CancellationToken.None);

        var origins = ObserveOriginMetric();

        Assert.Contains(origins, tags => tags["key"] == "default" && tags["kind"] == nameof(RetentionPolicy) && tags["origin"] == "CodeDefault");
    }

    [Fact]
    public async Task Host_starts_with_the_code_default_when_the_admin_api_is_down()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services
            .AddRegistryClient(new RegistryClientOptions
            {
                // Porta discard: a conexão é recusada na hora, como um Admin.Api fora do ar.
                BaseAddress = new Uri("http://127.0.0.1:9/"),
                LocalCopyDirectory = _localCopies.Path,
            })
            .AddRegistryConfig(RegistryItems.SourceProfile(RegistryDefaults.InoaProfile))
            .AddRegistryConfig(RegistryItems.FieldPolicySet);
        using var host = builder.Build();

        await host.StartAsync();
        var profile = host.Services.GetRequiredService<IRegistryConfig<SourceProfile>>();
        var keyedProfile = host.Services.GetRequiredKeyedService<IRegistryConfig<SourceProfile>>(RegistryDefaults.InoaProfile.SourceId);
        var policy = host.Services.GetRequiredService<IRegistryConfig<FieldPolicySet>>();
        await host.StopAsync();

        Assert.Same(profile, keyedProfile);
        Assert.Equal(RegistryConfigOrigin.CodeDefault, profile.Origin);
        Assert.Same(RegistryDefaults.InoaProfile, profile.Current);
        Assert.Equal(RegistryConfigOrigin.CodeDefault, policy.Origin);
        Assert.Same(RegistryDefaults.FieldPolicySet, policy.Current);
    }

    private RegistryConfig<RetentionPolicy> ConfigFor(
        StubRegistryApi api,
        params IRegistryConfigObserver<RetentionPolicy>[] observers) =>
        new(
            RegistryItems.RetentionPolicy,
            api.CreateClient(),
            new RegistryLocalCopy(_localCopies.Path, NullLogger<RegistryLocalCopy>.Instance),
            NullLogger<RegistryConfig<RetentionPolicy>>.Instance,
            observers);

    private static RegistryActiveVersion Retention(int version, int candidateInboxDays) =>
        new(version, JsonSerializer.SerializeToElement(
            new RetentionPolicy(sources: [], DefaultRetention.KeepAll, candidateInboxDays, outboxDays: 0), RegistryContent.Options));

    private sealed class RecordingObserver : IRegistryConfigObserver<RetentionPolicy>
    {
        public List<RegistryConfigChange<RetentionPolicy>> Changes { get; } = [];

        public void OnChanged(RegistryConfigChange<RetentionPolicy> change) => Changes.Add(change);
    }

    private sealed class FailingObserver : IRegistryConfigObserver<RetentionPolicy>
    {
        public void OnChanged(RegistryConfigChange<RetentionPolicy> change) =>
            throw new InvalidOperationException("Observador quebrado de propósito.");
    }

    private static List<Dictionary<string, string?>> ObserveOriginMetric()
    {
        var observed = new List<Dictionary<string, string?>>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == RegistryConfigCatalog.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((_, _, tags, _) =>
            observed.Add(tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value?.ToString())));
        listener.Start();
        listener.RecordObservableInstruments();
        return observed;
    }
}
