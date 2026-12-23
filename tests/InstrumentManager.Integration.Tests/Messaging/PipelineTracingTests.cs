using System.Collections.Concurrent;
using System.Diagnostics;
using InstrumentManager.Contracts;
using InstrumentManager.Normalizer.Outbox;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// T-30 (requisito 9.1): um lote do CDB forma um único trace do Landing ao Master e à publicação, com o contexto
/// passando pelas tabelas (<c>raw_batches</c>, outbox) e pelos cabeçalhos do Kafka, e cada span leva o <c>BatchId</c>.
/// </summary>
[Collection(KafkaPipelineCollection.Name)]
public sealed class PipelineTracingTests(PostgresFixture postgres, KafkaFixture kafka)
{
    [Fact]
    public async Task Cdb_batch_forms_one_trace_from_landing_to_the_published_event()
    {
        var batchId = "batch-trace-" + Guid.CreateVersion7().ToString("n");
        var spans = new ConcurrentQueue<Activity>();
        using var tracing = OpenTelemetry.Sdk.CreateTracerProviderBuilder()
            .AddSource(TelemetryServiceCollectionExtensions.InstrumentManagerSources)
            .AddProcessor(new CollectingProcessor(spans))
            .Build();
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        await using var hosts = new PipelineHosts(connectionString, kafka.Options, CandidateTransport.Kafka);
        await hosts.InitializeAsync();

        await hosts.LandThroughLandingAsync(batchId, "inoa", "cdb-cdbr260086u.json");
        await hosts.RunAsync();
        await hosts.Normalizer.Services.GetRequiredService<IdentityOutboxDispatcher>().DrainAsync(CancellationToken.None);
        tracing.ForceFlush();

        var landing = Assert.Single(spans, span => span.OperationName == "landing store" && Correlation(span) == batchId);
        Assert.Equal(default, landing.ParentSpanId);
        Assert.Equal("inoa", landing.GetTagItem(PipelineTracing.SourceIdTag));
        var trace = spans.Where(span => span.TraceId == landing.TraceId).ToArray();
        Assert.All(trace, span => Assert.Equal(batchId, Correlation(span)));
        var names = trace.Select(span => span.OperationName).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("normalizer normalize", names);
        Assert.Contains($"{Topics.InstrumentCandidate} publish", names);
        Assert.Contains($"{Topics.InstrumentCandidate} process", names);
        Assert.Contains($"outbox {EventTypes.InstrumentCreated}", names);
        Assert.Contains($"{Topics.InstrumentEvents} publish", names);
        Assert.Contains($"{Topics.Ingest} publish", names);
        AssertEveryParentIsInTheTrace(trace);
    }

    [Fact]
    public async Task Consumer_span_is_a_child_of_the_producer_span_from_the_kafka_headers()
    {
        var batchId = "batch-trace-" + Guid.CreateVersion7().ToString("n");
        var spans = new ConcurrentQueue<Activity>();
        using var tracing = OpenTelemetry.Sdk.CreateTracerProviderBuilder()
            .AddSource(TelemetryServiceCollectionExtensions.InstrumentManagerSources)
            .AddProcessor(new CollectingProcessor(spans))
            .Build();
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        await using var hosts = new PipelineHosts(connectionString, kafka.Options, CandidateTransport.Kafka);
        await hosts.InitializeAsync();

        await hosts.LandThroughLandingAsync(batchId, "inoa", "cdb-cdbr260086u.json");
        await hosts.ApplyAsync();
        tracing.ForceFlush();

        var produced = Assert.Single(spans, span =>
            span.OperationName == $"{Topics.InstrumentCandidate} publish" && Correlation(span) == batchId);
        var consumed = Assert.Single(spans, span =>
            span.OperationName == $"{Topics.InstrumentCandidate} process" && Correlation(span) == batchId);
        Assert.Equal(ActivityKind.Producer, produced.Kind);
        Assert.Equal(ActivityKind.Consumer, consumed.Kind);
        Assert.Equal(produced.TraceId, consumed.TraceId);
        Assert.Equal(produced.SpanId, consumed.ParentSpanId);
    }

    private static string? Correlation(Activity span) =>
        span.GetTagItem(PipelineTracing.CorrelationIdTag) as string;

    private static void AssertEveryParentIsInTheTrace(IReadOnlyCollection<Activity> trace)
    {
        var spanIds = trace.Select(span => span.SpanId).ToHashSet();
        Assert.All(
            trace.Where(span => span.ParentSpanId != default),
            span => Assert.Contains(span.ParentSpanId, spanIds));
    }

    /// <summary>Guarda os spans encerrados; o consumidor do Master os encerra em outra thread.</summary>
    private sealed class CollectingProcessor(ConcurrentQueue<Activity> spans) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data) => spans.Enqueue(data);
    }
}
