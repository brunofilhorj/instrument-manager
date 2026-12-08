using System.Collections.Concurrent;
using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Identity;

public sealed class InMemoryAliasCache : IAliasCache
{
    private readonly ConcurrentDictionary<string, IReadOnlyList<AliasCandidate>> _entries = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<AliasCandidate>?> ReadAsync(
        IdentifierType type,
        string value,
        CancellationToken cancellationToken)
    {
        var found = _entries.TryGetValue(Key(type, value), out var aliases);
        return Task.FromResult(found ? aliases : null);
    }

    public Task WriteAsync(
        IdentifierType type,
        string value,
        IReadOnlyList<AliasCandidate> aliases,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        _entries[Key(type, value)] = aliases;
        return Task.CompletedTask;
    }

    public Task InvalidateAsync(IdentifierType type, string value, CancellationToken cancellationToken)
    {
        _entries.TryRemove(Key(type, value), out _);
        return Task.CompletedTask;
    }

    private static string Key(IdentifierType type, string value) => $"{type}\n{value}";
}
