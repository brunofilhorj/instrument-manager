using System.Diagnostics;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Telemetry;
using Npgsql;

namespace InstrumentManager.Normalizer.Pending;

/// <summary>
/// Tries again the items that waited for an instrument, when an alias they cite shows up or the deadline passes. The
/// failure of one item does not hold the others, and it is tried again in the next round.
/// </summary>
public sealed class PendingReferencePump(
    PendingReferenceStore store,
    IdentityResolver identity,
    EnrichmentProcessor enrichment,
    CandidateProcessor candidates,
    IRegistryCollection<SourceProfile> profiles,
    IRegistryCollection<EnrichmentType> types,
    PendingReferenceMetrics metrics,
    ILogger<PendingReferencePump> logger)
{
    /// <summary>Returns how many items stopped waiting.</summary>
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        var settled = 0;
        foreach (var pending in await store.DueAsync(cancellationToken))
        {
            using var activity = PipelineTracing.StartStage("normalizer retry reference", correlationId: null, pending.TraceParent);
            activity?.SetTag(PipelineTracing.SourceIdTag, pending.Key.SourceId);
            try
            {
                if (await TryAgainAsync(pending, cancellationToken))
                    settled++;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
                logger.LogError(exception, "Pending item {Item} failed; it will be tried again.", pending.Key);
            }
        }

        metrics.Record(await store.BacklogAsync(cancellationToken));
        return settled;
    }

    private async Task<bool> TryAgainAsync(PendingReference pending, CancellationToken cancellationToken)
    {
        var waits = true;
        if (profiles.Find(pending.Key.SourceId) is { } config)
        {
            // Another replica may have added the alias, and the cache of this one still says there is none.
            await identity.ForgetAsync(pending.Missing, cancellationToken);
            waits = await ReplayAsync(pending, config.Current, cancellationToken);
        }

        if (!waits)
        {
            await store.RemoveAsync(pending, cancellationToken);
            return true;
        }

        if (await store.KeepWaitingAsync(pending, types.Find(pending.Key.ItemType)?.Current.Criticality, cancellationToken))
            logger.LogWarning("Pending item {Item} passed its deadline without an instrument.", pending.Key);
        return false;
    }

    private async Task<bool> ReplayAsync(PendingReference pending, SourceProfile profile, CancellationToken cancellationToken)
    {
        try
        {
            if (pending.Key.ItemType == PendingKey.Candidate)
                return !await candidates.ReplayAsync(Read<HeldCandidate>(pending), profile, cancellationToken);

            return (await enrichment.ReplayAsync(Read<HeldEnrichment>(pending), profile, cancellationToken)).Waits;
        }
        catch (PostgresException exception) when (ItemErrors.IsRefusedData(exception))
        {
            logger.LogWarning(exception, "Pending item {Item} rejected.", pending.Key);
            return false;
        }
    }

    private static T Read<T>(PendingReference pending) =>
        JsonSerializer.Deserialize<T>(pending.Payload, PendingReferenceStore.Json)!;
}
