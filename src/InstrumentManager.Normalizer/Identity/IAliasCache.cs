using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Identity;

public interface IAliasCache
{
    Task<IReadOnlyList<AliasCandidate>?> ReadAsync(
        IdentifierType type,
        string value,
        CancellationToken cancellationToken);

    Task WriteAsync(
        IdentifierType type,
        string value,
        IReadOnlyList<AliasCandidate> aliases,
        CancellationToken cancellationToken);

    Task InvalidateAsync(IdentifierType type, string value, CancellationToken cancellationToken);
}
