using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Landing.Retention;

/// <summary>
/// Apaga objeto e linha dos lotes vencidos. Preserva o último de cada chave e os referenciados
/// por claim de <c>ResolvedField</c> vigente. Os prazos vêm da <see cref="RetentionPolicy"/> a cada rodada.
/// </summary>
public sealed class LandingRetentionCleaner(
    IRawBatchStore batches,
    IRawStorage storage,
    CurrentClaimBatches currentClaims,
    IRegistryConfig<RetentionPolicy> retention,
    TimeProvider time)
{
    public async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        var policy = retention.Current;
        var now = time.GetUtcNow();
        var stored = await batches.ListAsync(cancellationToken);
        var referenced = await currentClaims.ListAsync(cancellationToken);
        var latest = LatestOfEachKey(stored);
        var deleted = 0;

        foreach (var batch in stored)
        {
            var keep = RetentionDecider.Keep(
                new LandingBatchRetention(
                    batch.RecordedAt,
                    batch.CadastralChange,
                    latest.Contains(batch.BatchId),
                    referenced.Contains(batch.BatchId)),
                policy.ForSource(batch.SourceId),
                now);
            if (keep)
                continue;

            await batches.DeleteAsync(batch.BatchId, cancellationToken);
            if (await batches.CountByHashAsync(batch.Hash, cancellationToken) == 0)
                await storage.DeleteAsync(batch.ObjectUri, cancellationToken);

            deleted++;
        }

        return deleted;
    }

    private static HashSet<string> LatestOfEachKey(IReadOnlyList<RawBatch> stored)
    {
        var latest = new Dictionary<string, RawBatch>(StringComparer.Ordinal);
        foreach (var batch in stored)
        {
            var key = batch.SourceId + "\n" + RawBatchKey.FromBatchId(batch.BatchId);
            if (!latest.TryGetValue(key, out var current)
                || batch.RecordedAt > current.RecordedAt
                || (batch.RecordedAt == current.RecordedAt
                    && string.CompareOrdinal(batch.BatchId, current.BatchId) > 0))
            {
                latest[key] = batch;
            }
        }

        return latest.Values.Select(batch => batch.BatchId).ToHashSet(StringComparer.Ordinal);
    }
}
