using InstrumentManager.Admin.Api;
using InstrumentManager.Admin.Api.EventLog;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// T-29a: com o Kafka ligado, a Admin.Api consome os quatro tópicos do diário, e o resumo de lote publicado
/// em Avro no <c>im.ingest.v1</c> vira uma linha do diário.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class EventLogKafkaTests(PostgresFixture postgres, KafkaFixture kafka)
{
    [Fact]
    public void Admin_api_with_kafka_consumes_the_event_log_topics()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Local" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{AdminServiceCollectionExtensions.ConnectionStringName}"] = "Host=localhost;Database=unused",
            [$"{AdminServiceCollectionExtensions.KafkaSection}:Enabled"] = "true",
            [$"{AdminServiceCollectionExtensions.KafkaSection}:BootstrapServers"] = "localhost:9",
        });
        builder.Services.AddAdminApi(builder.Configuration, builder.Environment);
        using var app = builder.Build();

        Assert.Equal(
            AdminServiceCollectionExtensions.EventLogTopics.Count,
            app.Services.GetServices<IHostedService>().OfType<KafkaConsumerHost<object>>().Count());
    }

    [Fact]
    public async Task Batch_summary_published_on_the_ingest_topic_is_recorded_once()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await AdminSchema.ApplyAsync(dataSource);
        var builder = Host.CreateApplicationBuilder();
        builder.Services
            .AddSingleton(dataSource)
            .AddSingleton(TimeProvider.System)
            .AddSingleton<EventLogStore>()
            .AddKafkaMessaging(kafka.Options)
            .AddKafkaConsumer<object, EventLogHandler>(new KafkaConsumerOptions
            {
                Topic = Topics.Ingest,
                GroupId = "event-log-" + Guid.CreateVersion7().ToString("n"),
            });
        using var host = builder.Build();
        await host.StartAsync();

        var batchId = "batch-" + Guid.CreateVersion7().ToString("n");
        var envelope = new EventEnvelope<object>(
            Guid.CreateVersion7().ToString(),
            EventTypes.IngestBatchNormalized,
            1,
            "inoa:" + batchId,
            DateTimeOffset.UtcNow,
            batchId,
            null,
            new IngestBatchNormalized("inoa", batchId, "inoa.json", 0, 3, [new SkippedItems(IngestSkipReasons.ScopeOff, "CDB", 1, ["CETIP_CODE:CDB900TESTE4"])]));
        var producer = host.Services.GetRequiredService<IEventProducer<object>>();
        await producer.ProduceAsync(Topics.Ingest, envelope.Subject, envelope, CancellationToken.None);
        await producer.ProduceAsync(Topics.Ingest, envelope.Subject, envelope, CancellationToken.None);

        var store = host.Services.GetRequiredService<EventLogStore>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        IReadOnlyList<EventLogEntry> found = [];
        while (DateTime.UtcNow < deadline && found.Count == 0)
        {
            found = (await store.ListAsync(new EventLogFilter(Topics.Ingest, null, batchId, null, 10), CancellationToken.None)).Items;
            await Task.Delay(200);
        }

        await Task.Delay(1000);
        found = (await store.ListAsync(new EventLogFilter(Topics.Ingest, null, batchId, null, 10), CancellationToken.None)).Items;
        await host.StopAsync();

        var entry = Assert.Single(found);
        Assert.Equal(envelope.EventId, entry.Id);
        Assert.Equal(batchId, entry.CorrelationId);
        Assert.Equal("CETIP_CODE:CDB900TESTE4", entry.Payload.GetProperty("skipped")[0].GetProperty("examples")[0].GetString());
        Assert.Equal(3, entry.Payload.GetProperty("profileVersion").GetInt32());
    }
}
