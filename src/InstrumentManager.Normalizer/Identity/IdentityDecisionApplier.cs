using InstrumentManager.Contracts;
using Npgsql;

namespace InstrumentManager.Normalizer.Identity;

/// <summary>
/// Aplica no resolvedor a decisão de identidade publicada pelo Quality.
/// Depois de gravar, invalida o cache dos aliases tocados para a próxima ingestão ver o dono novo.
/// </summary>
public sealed class IdentityDecisionApplier(NpgsqlDataSource dataSource, IAliasCache cache, TimeProvider time)
{
    private readonly IdentityStore _store = new(dataSource);

    public async Task ApplyAsync(
        EventEnvelope<DqResolved> envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(cache);

        var touched = await _store.ApplyResolvedAsync(envelope, time.GetUtcNow(), cancellationToken);
        foreach (var identifier in touched)
            await cache.InvalidateAsync(identifier.Type, identifier.Value, cancellationToken);
    }
}
