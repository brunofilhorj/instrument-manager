using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Identity;

/// <summary>
/// A Fase 0 não abre conexão com o ElastiCache. O stub responde como cache vazio;
/// o resolvedor continua lendo o PostgreSQL.
/// </summary>
public sealed class RedisAliasCache : IAliasCache
{
    public Task<IReadOnlyList<AliasCandidate>?> ReadAsync(
        IdentifierType type,
        string value,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AliasCandidate>?>(null);

    public Task WriteAsync(
        IdentifierType type,
        string value,
        IReadOnlyList<AliasCandidate> aliases,
        CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task InvalidateAsync(IdentifierType type, string value, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
