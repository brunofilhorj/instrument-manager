namespace InstrumentManager.Sources;

public interface ISourceContext
{
    ValueTask PublishAsync(RawEnvelope envelope, CancellationToken cancellationToken);

    ICheckpointStore Checkpoints { get; }
}
