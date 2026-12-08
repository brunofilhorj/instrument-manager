using System.Collections.Concurrent;

namespace InstrumentManager.Sources;

public sealed class InMemoryCheckpointStore : ICheckpointStore
{
    private readonly ConcurrentDictionary<string, string> _offsets = new(StringComparer.Ordinal);

    public ValueTask<string?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var found = _offsets.TryGetValue(RequiredKey(key), out var offset);
        return ValueTask.FromResult(found ? offset : null);
    }

    public ValueTask WriteAsync(string key, string offset, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(offset))
            throw new ArgumentException("Offset vazio.", nameof(offset));

        _offsets[RequiredKey(key)] = offset;
        return ValueTask.CompletedTask;
    }

    private static string RequiredKey(string key) =>
        string.IsNullOrWhiteSpace(key)
            ? throw new ArgumentException("Chave de checkpoint vazia.", nameof(key))
            : key;
}
