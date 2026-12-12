using InstrumentManager.Sources;

namespace InstrumentManager.Sources.Inoa;

public sealed class InoaKafkaSource : IInstrumentSource
{
    public InoaKafkaSource(string topic, string? bootstrapServers = null, string sourceId = InoaFileSource.DefaultSourceId)
    {
        Topic = Required(topic, nameof(topic));
        BootstrapServers = string.IsNullOrWhiteSpace(bootstrapServers) ? null : bootstrapServers.Trim();
        SourceId = Required(sourceId, nameof(sourceId));
    }

    public string SourceId { get; }

    public string Topic { get; }

    public string? BootstrapServers { get; }

    public string Format => InoaFormats.Json;

    public SourceCapabilities Capabilities =>
        SourceCapabilities.Push | SourceCapabilities.Snapshot | SourceCapabilities.Backfill;

    public Task StartAsync(ISourceContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<SourceHealth> CheckHealthAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(SourceHealth.Degraded(
            "O adaptador Kafka do Inoa compila na Fase 0, mas ainda não consome mensagens."));
    }

    private static string Required(string value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{name} vazio.", name)
            : value.Trim();
}
