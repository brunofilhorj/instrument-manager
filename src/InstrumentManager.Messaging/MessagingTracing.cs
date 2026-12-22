using System.Diagnostics;
using Confluent.Kafka;
using InstrumentManager.Telemetry;

namespace InstrumentManager.Messaging;

/// <summary>
/// Contexto de trace W3C nos cabeçalhos Kafka: o produtor abre um span de publicação e injeta o contexto dele,
/// e o consumidor abre uma atividade filha do que veio no cabeçalho. Os dois levam o <c>CorrelationId</c>.
/// </summary>
public static class MessagingTracing
{
    public const string SourceName = "InstrumentManager.Messaging";

    private static readonly ActivitySource Source = new(SourceName);

    public static Activity? StartProduce(string topic, string? correlationId)
    {
        var activity = Source.StartActivity($"{topic} publish", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", topic);
        if (correlationId is not null)
            activity?.SetTag(PipelineTracing.CorrelationIdTag, correlationId);
        return activity;
    }

    public static void InjectCurrentContext(Headers headers) =>
        DistributedContextPropagator.Current.Inject(
            Activity.Current,
            headers,
            static (carrier, name, value) => ((Headers)carrier!).AddString(name, value));

    public static Activity? StartConsume(ConsumeResult<string, byte[]> result)
    {
        DistributedContextPropagator.Current.ExtractTraceIdAndState(
            result.Message.Headers,
            static (object? carrier, string name, out string? value, out IEnumerable<string>? values) =>
            {
                value = ((Headers?)carrier).GetString(name);
                values = null;
            },
            out var traceParent,
            out var traceState);
        ActivityContext.TryParse(traceParent, traceState, isRemote: true, out var parent);

        var activity = Source.StartActivity($"{result.Topic} process", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", result.Topic);
        activity?.SetTag(PipelineTracing.CorrelationIdTag, result.Message.Headers.GetString(MessageHeaders.CorrelationId));
        return activity;
    }
}
