using System.Net;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace InstrumentManager.Integration.Tests.Messaging;

[Collection(KafkaPipelineCollection.Name)]
public sealed class EnrichmentHostTests(PostgresFixture postgres, KafkaFixture kafka)
{
    [Fact]
    public async Task Received_item_comes_out_as_applied_through_kafka()
    {
        const string key = "synthetic:host-demo:item-1";
        await using var host = new EnrichmentHostFactory(await postgres.CreateIsolatedDatabaseAsync(), kafka.Options);
        host.Types.Set(new EnrichmentType(
            "host-demo",
            1,
            JsonSerializer.SerializeToElement(new { type = "object" }),
            EnrichmentShape.State,
            EnrichmentDestination.Facet,
            Criticality.Normal,
            ["internal"]));
        host.Policies.Set(new EnrichmentPolicy("host-demo", [new EnrichmentRule([], [], ApprovalMode.Automatic)]));

        using var health = await host.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        await host.Services.GetRequiredService<IEventProducer<EnrichmentReceived>>().ProduceAsync(
            Topics.EnrichmentReceived,
            key,
            new EventEnvelope<EnrichmentReceived>(
                Guid.CreateVersion7().ToString(),
                EventTypes.EnrichmentReceived,
                1,
                key,
                DateTimeOffset.UtcNow,
                "batch-1",
                null,
                new EnrichmentReceived(
                    "synthetic",
                    "host-demo",
                    1,
                    "item-1",
                    EnrichmentOperation.Upsert,
                    "Active",
                    [new ResolvedReference("main", true, "instr-1", "Equity")],
                    new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero),
                    JsonSerializer.SerializeToElement(new { value = 1 }))),
            CancellationToken.None);

        var message = Assert.Single(kafka.ReadFromStart(Topics.EnrichmentEvents, 1, TimeSpan.FromSeconds(30), key));
        var envelope = await host.Services.GetRequiredService<IEventSerializer<object>>()
            .DeserializeAsync(message.Message.Value, Topics.EnrichmentEvents);
        var applied = Assert.IsType<EnrichmentApplied>(envelope.Data);
        Assert.Equal(["instr-1"], applied.InstrumentIds);
        Assert.Equal("batch-1", envelope.CorrelationId);
    }
}
