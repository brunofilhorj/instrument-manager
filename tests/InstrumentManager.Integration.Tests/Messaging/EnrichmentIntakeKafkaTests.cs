using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing;
using InstrumentManager.Landing.Intake;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Messaging;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Outbox;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>From the inbound topic to the internal one: Landing stores, Normalizer resolves and publishes.</summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class EnrichmentIntakeKafkaTests(PostgresFixture postgres, KafkaFixture kafka) : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-intake-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public async Task Submission_in_the_topic_is_stored_once_and_reaches_the_internal_topic()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        var itemKey = "A-" + Guid.CreateVersion7().ToString("n");
        var submitted = Submitted("parceiro", itemKey);
        using var landing = Build(connectionString, "Landing", builder => builder.Services.AddLanding(builder.Configuration));
        using var normalizer = Build(connectionString, "Normalizer", builder =>
        {
            builder.Services.AddNormalizer(builder.Configuration);
            builder.Services.AddSingleton<IRegistryCollection<SourceProfile>>(new FixedSourceProfiles(new SourceProfile(
                "parceiro", canCreateInstruments: false, [new SourceTarget([], [], SourceMode.Active, ["analysis"])])));
            builder.Services.AddSingleton<IRegistryCollection<EnrichmentType>>(new FixedEnrichmentTypes("analysis"));
        });
        await landing.StartAsync();
        try
        {
            // Twice, as a producer that retries.
            var producer = landing.Services.GetRequiredService<IEventProducer<EnrichmentSubmission>>();
            await producer.ProduceAsync(Topics.EnrichmentInbound, submitted.Subject, submitted, CancellationToken.None);
            await producer.ProduceAsync(Topics.EnrichmentInbound, submitted.Subject, submitted, CancellationToken.None);
            await ConsumerGroupLag.WaitUntilCaughtUpAsync(
                kafka.Options.BootstrapServers, LandingServiceCollectionExtensions.EnrichmentConsumerGroup, Topics.EnrichmentInbound, Timeout);
        }
        finally
        {
            await landing.StopAsync();
        }

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var batches = dataSource.CreateCommand("SELECT string_agg(source_id || '|' || format, ',') FROM raw_batches");
        Assert.Equal("parceiro|" + EnrichmentFormats.Json, await batches.ExecuteScalarAsync());

        await normalizer.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single().StartAsync(CancellationToken.None);
        Assert.Equal(1, await normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None));
        await normalizer.Services.GetRequiredService<IdentityOutboxDispatcher>().DrainAsync(CancellationToken.None);

        var message = Assert.Single(kafka.ReadFromStart(Topics.EnrichmentReceived, 1, Timeout, key: submitted.Subject));
        var received = await normalizer.Services.GetRequiredService<IEventSerializer<EnrichmentReceived>>()
            .DeserializeAsync(message.Message.Value, Topics.EnrichmentReceived);
        Assert.Equal((itemKey, "Active"), (received.Data.ItemKey, received.Data.Mode));
        Assert.Equal(1, received.Data.Payload.GetProperty("score").GetInt32());
    }

    [Fact]
    public async Task Handler_only_finishes_when_the_batch_is_stored_and_fails_with_it()
    {
        var inbox = new RawReceivedInbox();
        var handler = new EnrichmentIntakeHandler(
            new RawReceivedSourceContext(inbox, new InMemoryCheckpointStore(), TimeProvider.System), TimeProvider.System);
        await using var deliveries = inbox.ReadAllAsync(CancellationToken.None).GetAsyncEnumerator();

        var stored = handler.HandleAsync(Submitted(" parceiro ", "A-1"), CancellationToken.None);
        Assert.True(await deliveries.MoveNextAsync());
        Assert.False(stored.IsCompleted);
        Assert.Equal("parceiro", deliveries.Current.Envelope.Data.SourceId);
        deliveries.Current.Acknowledge();
        await stored;

        var failed = handler.HandleAsync(Submitted("parceiro", "A-2"), CancellationToken.None);
        Assert.True(await deliveries.MoveNextAsync());
        deliveries.Current.Fail(new IOException("disk full"));
        await Assert.ThrowsAsync<IOException>(() => failed);

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(Submitted(" ", "A-3"), CancellationToken.None));
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private static EventEnvelope<EnrichmentSubmission> Submitted(string sourceId, string itemKey) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.EnrichmentSubmitted,
            1,
            $"{sourceId}:analysis:{itemKey}",
            DateTimeOffset.UtcNow,
            null,
            null,
            new EnrichmentSubmission(
                sourceId, "analysis", 1, itemKey, EnrichmentOperation.Upsert, [], DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(new { score = 1 })));

    private IHost Build(string connectionString, string section, Action<HostApplicationBuilder> register)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{section}"] = connectionString,
            [$"{section}:StoragePath"] = _storagePath,
            [$"{section}:CandidateTransport"] = "Kafka",
            [$"{section}:Kafka:BootstrapServers"] = kafka.Options.BootstrapServers,
            [$"{section}:Kafka:SchemaRegistryUrl"] = kafka.Options.SchemaRegistryUrl,
        });
        register(builder);
        return builder.Build();
    }
}
