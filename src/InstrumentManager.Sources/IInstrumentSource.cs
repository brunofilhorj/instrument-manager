namespace InstrumentManager.Sources;

public interface IInstrumentSource
{
    string SourceId { get; }

    SourceCapabilities Capabilities { get; }

    Task StartAsync(ISourceContext context, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);

    Task<SourceHealth> CheckHealthAsync(CancellationToken cancellationToken);
}
