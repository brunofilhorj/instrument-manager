using InstrumentManager.Domain;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

public class InoaKafkaSourceTests
{
    [Fact]
    public async Task Skeleton_does_not_consume_and_reports_why()
    {
        var source = new InoaKafkaSource("inoa.instruments", "localhost:9092");
        var context = new IdleSourceContext();

        await source.StartAsync(context, CancellationToken.None);
        await source.StopAsync(CancellationToken.None);
        var health = await source.CheckHealthAsync(CancellationToken.None);

        Assert.Equal(KnownSources.Inoa, source.SourceId);
        Assert.Equal(InoaFormats.Json, source.Format);
        Assert.Equal("inoa.instruments", source.Topic);
        Assert.Equal(
            SourceCapabilities.Push | SourceCapabilities.Snapshot | SourceCapabilities.Backfill,
            source.Capabilities);
        Assert.Equal(SourceHealthStatus.Degraded, health.Status);
        Assert.False(string.IsNullOrWhiteSpace(health.Detail));
        Assert.Empty(context.Published);
    }

    private sealed class IdleSourceContext : ISourceContext
    {
        public List<RawEnvelope> Published { get; } = [];

        public ICheckpointStore Checkpoints { get; } = new InMemoryCheckpointStore();

        public ValueTask PublishAsync(RawEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return ValueTask.CompletedTask;
        }
    }
}
