using InstrumentManager.Admin.Api.Activation;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace InstrumentManager.Integration.Tests.Registry;

/// <summary>
/// Requisito 3.3 na persistência: toda ativação grava o evento na <c>admin_outbox</c>, na mesma transação,
/// e o job de vigência ativa as versões aprovadas quando o <c>effective_from</c> chega.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class RegistryActivationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Seed_announces_the_initial_version_of_every_item()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);

        var outbox = await bed.OutboxAsync();

        Assert.Equal(
            ["CurationSla/default", "EnrichmentType/instrumentAttributes", "FieldPolicySet/default", "RetentionPolicy/default", KnownSources.Inoa, KnownSources.Nelogica],
            outbox.Select(row => row.Subject).Order(StringComparer.Ordinal));
        Assert.Equal(EventTypes.SourceRegistered, Assert.Single(outbox, row => row.Subject == KnownSources.Inoa).Type);
        Assert.Equal(EventTypes.SourceRegistered, Assert.Single(outbox, row => row.Subject == KnownSources.Nelogica).Type);
        Assert.All(
            outbox.Where(row => row.Subject is not KnownSources.Inoa and not KnownSources.Nelogica),
            row => Assert.Equal(EventTypes.PolicyChanged, row.Type));
    }

    [Fact]
    public async Task Seeding_again_announces_nothing_new()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);

        await bed.Store.SeedAsync(RegistrySeed.FromDefaults());

        Assert.Equal(6, (await bed.OutboxAsync()).Count);
    }

    [Fact]
    public async Task Approving_a_source_profile_announces_source_registered_with_the_new_profile()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var active = RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(pending.VersionId, "bob"));

        var announced = Assert.Single(await bed.OutboxAsync(), row => row.EventId == RegistryActivationEvent.EventIdFor(active.VersionId));
        Assert.Equal(EventTypes.SourceRegistered, announced.Type);
        Assert.Equal(KnownSources.Inoa, announced.Subject);
        Assert.Equal(KnownSources.Inoa, announced.Payload.GetProperty(nameof(SourceRegistered.SourceId)).GetString());
        Assert.Equal(2, announced.Payload.GetProperty(nameof(SourceRegistered.Version)).GetInt32());
        var targets = announced.Payload.GetProperty(nameof(SourceRegistered.Profile)).GetProperty("targets");
        Assert.Equal("Shadow", targets[1].GetProperty("mode").GetString());
    }

    [Fact]
    public async Task Approving_a_policy_announces_policy_changed_keyed_by_its_path()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.RetentionChange("alice"));

        var active = RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(pending.VersionId, "bob"));

        var announced = Assert.Single(await bed.OutboxAsync(), row => row.EventId == RegistryActivationEvent.EventIdFor(active.VersionId));
        Assert.Equal(EventTypes.PolicyChanged, announced.Type);
        Assert.Equal("RetentionPolicy/default", announced.Subject);
        Assert.Equal("RetentionPolicy", announced.Payload.GetProperty(nameof(PolicyChanged.Kind)).GetString());
        Assert.Equal(RegistryKeys.Default, announced.Payload.GetProperty(nameof(PolicyChanged.Key)).GetString());
        Assert.Equal(14, announced.Payload.GetProperty(nameof(PolicyChanged.Content)).GetProperty("candidateInboxDays").GetInt32());
    }

    [Fact]
    public async Task Rejection_announces_nothing()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        RegistryTestBed.Succeeded(await bed.Store.RejectAsync(pending.VersionId, "bob", "Ainda não."));

        Assert.Equal(6, (await bed.OutboxAsync()).Count);
    }

    [Fact]
    public async Task Activation_job_activates_and_announces_only_versions_that_became_effective()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var effectiveFrom = RegistryTestBed.Start.AddDays(1);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice", effectiveFrom));
        RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(pending.VersionId, "bob"));
        var activator = new DueVersionActivator(bed.Store, NullLogger<DueVersionActivator>.Instance);

        var early = await activator.ActivateDueAsync(CancellationToken.None);
        bed.Clock.Now = effectiveFrom;
        var due = await activator.ActivateDueAsync(CancellationToken.None);

        Assert.Empty(early);
        Assert.Equal(pending.VersionId, Assert.Single(due).VersionId);
        Assert.Equal(pending.VersionId, (await bed.ActiveInoaProfileAsync()).VersionId);
        Assert.Contains(await bed.OutboxAsync(), row => row.EventId == RegistryActivationEvent.EventIdFor(pending.VersionId));
        Assert.Empty(await activator.ActivateDueAsync(CancellationToken.None));
    }
}
