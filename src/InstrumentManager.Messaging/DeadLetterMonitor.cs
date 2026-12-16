using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Messaging;

/// <summary>
/// Mede de tempos em tempos a DLQ de cada tópico que o host consome e publica as métricas
/// <c>im.dlq.pending</c> (mensagens à espera de replay) e <c>im.dlq.oldest_age</c> (segundos da mais antiga),
/// com o tópico como atributo. A exportação fica com o OpenTelemetry do host.
/// </summary>
public sealed class DeadLetterMonitor : BackgroundService
{
    public const string MeterName = "InstrumentManager.Messaging";

    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, DeadLetterBacklogSnapshot> _latest = new();
    private readonly IReadOnlyList<string> _topics;
    private readonly DeadLetterBacklog _backlog;
    private readonly ILogger<DeadLetterMonitor> _logger;
    private readonly Meter _meter = new(MeterName);

    public DeadLetterMonitor(
        IEnumerable<KafkaConsumerOptions> consumers,
        DeadLetterBacklog backlog,
        ILogger<DeadLetterMonitor> logger)
    {
        _topics = consumers.Select(consumer => consumer.Topic).Distinct().ToArray();
        _backlog = backlog;
        _logger = logger;
        _meter.CreateObservableGauge("im.dlq.pending", () => Observe(snapshot => snapshot.Pending), description: "Mensagens na DLQ à espera de replay.");
        _meter.CreateObservableGauge("im.dlq.oldest_age", () => Observe(snapshot => snapshot.OldestAge?.TotalSeconds ?? 0), unit: "s", description: "Idade da mensagem mais antiga à espera na DLQ.");
    }

    public override void Dispose()
    {
        _meter.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (var topic in _topics)
                Refresh(topic);

            await Task.Delay(Interval, stoppingToken);
        }
    }

    private void Refresh(string topic)
    {
        try
        {
            _latest[topic] = _backlog.Measure(topic);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Could not measure the dead-letter backlog of {Topic}.", topic);
        }
    }

    private IEnumerable<Measurement<T>> Observe<T>(Func<DeadLetterBacklogSnapshot, T> value)
        where T : struct =>
        _latest.Values.Select(snapshot => new Measurement<T>(value(snapshot), new KeyValuePair<string, object?>("topic", snapshot.Topic)));
}
