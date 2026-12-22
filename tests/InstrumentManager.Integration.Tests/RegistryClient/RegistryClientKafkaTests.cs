using InstrumentManager.Admin.Api.Outbox;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Integration.Tests.Messaging;
using InstrumentManager.Integration.Tests.Registry;
using InstrumentManager.Messaging;
using InstrumentManager.Registry.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>
/// T-13 da Fase 1: um host que subiu com o Admin.Api fora do ar fica no padrão do código e recarrega quando
/// uma versão é ativada e publicada no <c>im.admin.v1</c> (Avro, Schema Registry), sem voltar à API.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class RegistryClientKafkaTests(PostgresFixture postgres, KafkaFixture kafka) : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly TemporaryDirectory _localCopies = new();

    public void Dispose() => _localCopies.Dispose();

    [Fact]
    public async Task Activated_versions_published_on_the_admin_topic_reload_the_host_configuration()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        // Fonte só deste teste: o tópico é compartilhado pela coleção, e a chave isola as mensagens.
        var sourceId = $"client-{Guid.CreateVersion7():n}";
        using var host = await StartHostAsync(OffEverywhere(sourceId));
        var profile = host.Services.GetRequiredKeyedService<IRegistryConfig<SourceProfile>>(sourceId);
        Assert.Equal(RegistryConfigOrigin.CodeDefault, profile.Origin);

        await ActivateAsync(bed, RegistryTestBed.NewSourceProfile(sourceId, "alice"));
        await WaitUntilAsync(() => profile.Version == 1);
        Assert.Equal(RegistryConfigOrigin.Registry, profile.Origin);
        Assert.Equal(SourceMode.Shadow, Assert.Single(profile.Current.Targets).Mode);

        await ActivateAsync(bed, ActiveEverywhere(sourceId, "alice"));
        await WaitUntilAsync(() => profile.Version == 2);
        Assert.Equal(SourceMode.Active, Assert.Single(profile.Current.Targets).Mode);

        await host.StopAsync();
        var saved = await new RegistryLocalCopy(_localCopies.Path, NullLogger<RegistryLocalCopy>.Instance)
            .ReadAsync(RegistryItemKey.ForSourceProfile(sourceId), CancellationToken.None);
        Assert.Equal(2, saved?.Version);
    }

    [Fact]
    public async Task Profile_of_a_new_source_approved_with_the_host_running_is_available_without_a_restart()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var sourceId = $"new-{Guid.CreateVersion7():n}";
        using var host = await StartHostAsync(OffEverywhere("other"));
        var profiles = host.Services.GetRequiredService<IRegistryCollection<SourceProfile>>();
        Assert.Null(profiles.Find(sourceId));

        await ActivateAsync(bed, RegistryTestBed.NewSourceProfile(sourceId, "alice"));
        await WaitUntilAsync(() => profiles.Find(sourceId) is not null);
        Assert.Equal(SourceMode.Shadow, Assert.Single(profiles.Find(sourceId)!.Current.Targets).Mode);

        await ActivateAsync(bed, ActiveEverywhere(sourceId, "alice"));
        await WaitUntilAsync(() => profiles.Find(sourceId)!.Version == 2);
        Assert.Equal(SourceMode.Active, Assert.Single(profiles.Find(sourceId)!.Current.Targets).Mode);
        await host.StopAsync();
    }

    private async Task<IHost> StartHostAsync(SourceProfile codeDefault)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services
            .AddRegistryClient(
                new RegistryClientOptions
                {
                    // Porta discard: a conexão é recusada na hora, como um Admin.Api fora do ar.
                    BaseAddress = new Uri("http://127.0.0.1:9/"),
                    LocalCopyDirectory = _localCopies.Path,
                },
                kafka.Options)
            .AddRegistryConfig(RegistryItems.SourceProfile(codeDefault))
            .AddRegistryCollection(RegistryItems.SourceProfiles("Local"));
        var host = builder.Build();
        await host.StartAsync();
        return host;
    }

    /// <summary>Aprova por outra pessoa e publica a <c>admin_outbox</c> no Kafka.</summary>
    private async Task ActivateAsync(RegistryTestBed bed, RegistryProposal proposal)
    {
        var pending = await bed.PendingAsync(proposal);
        RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(pending.VersionId, "bob"));
        await DispatcherFor(bed).DrainAsync(CancellationToken.None);
    }

    private OutboxDispatcher DispatcherFor(RegistryTestBed bed)
    {
        var producer = new KafkaEventProducer<object>(
            MessagingServiceCollectionExtensions.BuildProducer(kafka.Options),
            new AvroEventSerializer<object>(kafka.CreateSchemaRegistryClient()));
        return new OutboxDispatcher(bed.DataSource, new KafkaOutboxPublisher(producer), bed.Clock);
    }

    private static SourceProfile OffEverywhere(string sourceId) =>
        new(sourceId, canCreateInstruments: false, targets: [new SourceTarget(RegistryDefaults.PhaseKinds, pathPrefixes: [], SourceMode.Off)]);

    private static RegistryProposal ActiveEverywhere(string sourceId, string author) =>
        new(
            RegistryItemKind.SourceProfile,
            sourceId,
            RegistryContentJson.Serialize(new SourceProfile(
                sourceId, canCreateInstruments: false, targets: [new SourceTarget(RegistryDefaults.PhaseKinds, pathPrefixes: [], SourceMode.Active)])),
            author,
            "Fonte passa a valer.");

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The registry configuration was not reloaded in time.");
            await Task.Delay(100);
        }
    }
}
