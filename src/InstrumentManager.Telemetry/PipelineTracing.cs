using System.Diagnostics;

namespace InstrumentManager.Telemetry;

/// <summary>
/// Spans das etapas do lote (Landing, Normalizer, outbox). Onde a passagem entre hosts é uma tabela, e não o Kafka,
/// o <c>traceparent</c> W3C vai gravado na linha (<see cref="CurrentTraceParent"/>) e a etapa seguinte abre o span
/// como filho dele (<see cref="StartStage"/>). Assim um lote forma um único trace do Landing à publicação (decisão 23).
/// </summary>
public static class PipelineTracing
{
    public const string SourceName = "InstrumentManager.Pipeline";

    /// <summary>Atributo com o <c>CorrelationId</c> do envelope: o <c>BatchId</c> do Landing.</summary>
    public const string CorrelationIdTag = "im.correlation_id";

    public const string SourceIdTag = "im.source_id";

    private static readonly ActivitySource Source = new(SourceName);

    /// <summary>
    /// Abre o span da etapa. Sem <paramref name="parentTraceParent"/> (ou com um valor inválido), filho da atividade
    /// corrente ou raiz de um trace novo.
    /// </summary>
    public static Activity? StartStage(
        string name,
        string? correlationId,
        string? parentTraceParent = null,
        ActivityKind kind = ActivityKind.Internal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var activity = ActivityContext.TryParse(parentTraceParent, null, isRemote: true, out var parent)
            ? Source.StartActivity(name, kind, parent)
            : Source.StartActivity(name, kind);
        if (correlationId is not null)
            activity?.SetTag(CorrelationIdTag, correlationId);
        return activity;
    }

    /// <summary>
    /// <c>traceparent</c> da atividade corrente, para gravar junto da linha que outra etapa vai ler.
    /// Nulo quando não há atividade gravada (sem ouvinte, nada é exportado).
    /// </summary>
    public static string? CurrentTraceParent() =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity ? activity.Id : null;
}
