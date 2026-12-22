using InstrumentManager.Domain.Registry;
using InstrumentManager.Integration.Tests.Registry;
using InstrumentManager.Registry.Client;
using Microsoft.Extensions.Logging.Abstractions;

namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>
/// T-13 da Fase 1: o cliente lê do Admin.Api de verdade a versão Active de cada tipo de configuração, no mesmo
/// JSON que o Registry grava. Garante que as opções de JSON do cliente e do Admin.Api não divergem.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class RegistryClientAdminApiTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly TemporaryDirectory _localCopies = new();
    private AdminApiFactory _api = null!;

    public async Task InitializeAsync() => _api = new AdminApiFactory(await postgres.CreateIsolatedDatabaseAsync());

    public async Task DisposeAsync()
    {
        await _api.DisposeAsync();
        _localCopies.Dispose();
    }

    [Fact]
    public async Task Seeded_items_load_from_the_registry_as_version_one()
    {
        using var profile = ConfigFor(RegistryItems.SourceProfile(RegistryDefaults.InoaProfile));
        using var policy = ConfigFor(RegistryItems.FieldPolicySet);
        using var sla = ConfigFor(RegistryItems.CurationSla);
        using var retention = ConfigFor(RegistryItems.RetentionPolicy);
        IRegistryConfigEntry[] entries = [profile, policy, sla, retention];

        foreach (var entry in entries)
            await entry.LoadAsync(CancellationToken.None);

        Assert.All(entries, entry => Assert.Equal((RegistryConfigOrigin.Registry, 1), (entry.Origin, entry.Version)));
        Assert.Equal(SourceMode.Active, Assert.Single(profile.Current.Targets).Mode);
        Assert.Equal(RegistryDefaults.PhaseKinds, profile.Current.Targets[0].Kinds);
        Assert.Equal(RegistryDefaults.FieldPolicySet.Document.SourceOrder, policy.Current.Document.SourceOrder);
        Assert.Equal(RegistryDefaults.FieldPolicySet.Document.Classes.Count, policy.Current.Document.Classes.Count);
        Assert.Equal(RegistryDefaults.CurationSla.Rules.Count, sla.Current.Rules.Count);
        Assert.Equal(RegistryDefaults.CandidateInboxDays, retention.Current.CandidateInboxDays);
    }

    [Fact]
    public async Task Collection_lists_the_profiles_of_the_registry()
    {
        using var profiles = new RegistryCollection<SourceProfile>(
            new RegistryItemSet<SourceProfile>(nameof(SourceProfile), CodeDefaults: []),
            new RegistryApiClient(_api.CreateClient()),
            new RegistryLocalCopy(_localCopies.Path, NullLogger<RegistryLocalCopy>.Instance),
            NullLoggerFactory.Instance);

        await profiles.LoadAsync(CancellationToken.None);

        Assert.True(profiles.IsComplete);
        Assert.Equal(["inoa", "nelogica"], profiles.All.Select(config => config.Current.SourceId));
        Assert.All(profiles.All, config => Assert.Equal((RegistryConfigOrigin.Registry, (int?)1), (config.Origin, config.Version)));
    }

    private RegistryConfig<T> ConfigFor<T>(RegistryItem<T> item)
        where T : class =>
        new(
            item,
            new RegistryApiClient(_api.CreateClient()),
            new RegistryLocalCopy(_localCopies.Path, NullLogger<RegistryLocalCopy>.Instance),
            NullLogger<RegistryConfig<T>>.Instance);
}
