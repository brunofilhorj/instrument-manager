using InstrumentManager.Admin.Api.Outbox;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Contracts;
using InstrumentManager.Integration.Tests.Registry;
using InstrumentManager.Messaging;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Saída da T-12 da Fase 1 (requisito 3.3): ativar uma versão no Registry publica o evento no <c>im.admin.v1</c>,
/// legível pelo schema registrado, com a chave do item.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class AdminEventsKafkaTests(PostgresFixture postgres, KafkaFixture kafka)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Activating_a_source_profile_publishes_source_registered_on_the_admin_topic()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        // Fonte só deste teste: o tópico é compartilhado pela coleção, e a chave isola as mensagens.
        var sourceId = $"kafka-{Guid.CreateVersion7():n}";
        var pending = await bed.PendingAsync(RegistryTestBed.NewSourceProfile(sourceId, "alice"));
        var active = RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(pending.VersionId, "bob"));

        await DispatcherFor(bed).DrainAsync(CancellationToken.None);

        var message = Assert.Single(kafka.ReadFromStart(Topics.Admin, 1, Timeout, key: sourceId));
        var envelope = await new AvroEventSerializer<object>(kafka.CreateSchemaRegistryClient())
            .DeserializeAsync(message.Message.Value, Topics.Admin);
        Assert.Equal(RegistryActivationEvent.EventIdFor(active.VersionId), envelope.EventId);
        Assert.Equal(EventTypes.SourceRegistered, envelope.Type);
        var registered = Assert.IsType<SourceRegistered>(envelope.Data);
        Assert.Equal(sourceId, registered.SourceId);
        Assert.Equal(1, registered.Version);
        Assert.Equal(sourceId, registered.Profile.GetProperty("sourceId").GetString());
        Assert.All(await bed.OutboxAsync(), row => Assert.True(row.IsPublished));
    }

    private OutboxDispatcher DispatcherFor(RegistryTestBed bed)
    {
        var producer = new KafkaEventProducer<object>(
            MessagingServiceCollectionExtensions.BuildProducer(kafka.Options),
            new AvroEventSerializer<object>(kafka.CreateSchemaRegistryClient()));
        return new OutboxDispatcher(bed.DataSource, new KafkaOutboxPublisher(producer), bed.Clock);
    }
}
