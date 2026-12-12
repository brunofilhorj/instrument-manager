namespace InstrumentManager.Sources;

public interface ICheckpointStore
{
    ValueTask<string?> ReadAsync(string key, CancellationToken cancellationToken);

    ValueTask WriteAsync(string key, string offset, CancellationToken cancellationToken);
}
