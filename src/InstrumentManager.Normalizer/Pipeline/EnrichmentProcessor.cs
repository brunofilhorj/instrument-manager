using System.Diagnostics.Metrics;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Outbox;
using InstrumentManager.Normalizer.Pending;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Takes one enrichment item to the Enrichment host: checks the type and the scope of the source, finds the
/// instruments it cites and queues <c>enrichment.received</c>. The content is not looked at here, and no instrument
/// is ever created. An item with an instrument still missing is held until the alias shows up.
/// </summary>
public sealed class EnrichmentProcessor(
    IRegistryCollection<EnrichmentType> types,
    IdentityResolver identity,
    EnrichmentOutbox outbox,
    PendingReferenceStore pendings,
    ILogger<EnrichmentProcessor> logger)
{
    private static readonly Meter Meter = new("InstrumentManager.Normalizer");
    private static readonly Counter<long> Discarded = Meter.CreateCounter<long>(
        "normalizer.enrichment.discarded",
        description: "Enrichment items that did not go on to the Enrichment host, by reason.");

    /// <param name="position">Position of the item in the batch, which identifies it if the batch runs again.</param>
    public async Task<EnrichmentOutcome> HandleAsync(
        string batchId,
        int position,
        EnrichmentSubmission item,
        SourceProfile source,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(source);

        var outcome = await PublishAsync(batchId, position, item, source, isReplay: false, cancellationToken);
        if (types.Find(item.Type)?.Current is not { } type)
            return outcome;

        var key = new PendingKey(source.SourceId, type.Name, item.ItemKey);

        // In a series each observation counts, so a new one does not replace the one that waits.
        if (outcome.Published && type.Shape is not EnrichmentShape.Series)
            await pendings.ReleaseAsync(key, item.ObservedAt, cancellationToken);
        if (outcome.Waits)
        {
            await pendings.HoldAsync(
                source,
                new PendingItem(
                    key,
                    outcome.Missing,
                    item.ObservedAt,
                    Required: !outcome.Published,
                    Kind: null,
                    new HeldEnrichment(batchId, position, item)),
                cancellationToken);
        }

        return outcome;
    }

    /// <summary>Tries an item that was held. The caller settles the pending row.</summary>
    public Task<EnrichmentOutcome> ReplayAsync(HeldEnrichment held, SourceProfile source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(source);
        return PublishAsync(held.BatchId, held.Position, held.Submission, source, isReplay: true, cancellationToken);
    }

    private async Task<EnrichmentOutcome> PublishAsync(
        string batchId,
        int position,
        EnrichmentSubmission item,
        SourceProfile source,
        bool isReplay,
        CancellationToken cancellationToken)
    {
        // The registered spelling goes on, so that the item key does not depend on how the producer wrote the type.
        var type = types.Find(item.Type)?.Current.Name;
        if (type is null)
            return Discard(batchId, source, item, type, IngestSkipReasons.UnregisteredType, "the type is not registered");
        if (!ScopeDecider.ReleasesEnrichment(source, type))
            return Discard(batchId, source, item, type, IngestSkipReasons.ScopeOff, "no target of the source releases the type");

        var matches = new List<(EnrichmentReference Reference, ReferenceMatch Match)>();
        foreach (var reference in item.References)
        {
            var match = await identity.FindReferenceAsync(IdentifiersOf(reference), source, $"{type} {item.ItemKey} ({reference.RefId})", cancellationToken);
            if (reference.Required && match is ReferenceMatch.Quarantined)
                return Ambiguous(batchId, source, item, type, reference);

            matches.Add((reference, match));
        }

        var unknown = matches.Where(entry => entry.Match is ReferenceMatch.NotFound).Select(entry => entry.Reference).ToArray();
        var missing = unknown.SelectMany(IdentifiersOf).ToArray();
        var found = matches.Select(entry => entry.Match).OfType<ReferenceMatch.Found>().ToArray();
        if (unknown.FirstOrDefault(reference => reference.Required) is { } required)
        {
            // Off for a class already known stays Off when the others show up.
            if (found.Length > 0 && ModeOf(source, type, found) is SourceMode.Off)
                return OffForTheClass(batchId, source, item, type);

            return Discard(batchId, source, item, type, IngestSkipReasons.PendingReference, $"reference {required.RefId} has no instrument", missing);
        }

        var mode = ModeOf(source, type, found);
        if (mode is SourceMode.Off)
            return OffForTheClass(batchId, source, item, type);

        var references = new List<ResolvedReference>(matches.Count);
        foreach (var (reference, match) in matches)
        {
            // Only now, so that a source that is Off adds no alias.
            var linked = match is ReferenceMatch.Found known
                ? await identity.LinkReferenceAsync(IdentifiersOf(reference), source, known, cancellationToken)
                : match;
            if (reference.Required && linked is not ReferenceMatch.Found)
                return Ambiguous(batchId, source, item, type, reference);

            var instrument = linked as ReferenceMatch.Found;
            references.Add(new ResolvedReference(
                reference.RefId, reference.Required, instrument?.InstrumentId.ToString(), instrument?.Kind.ToString()));
        }

        var resolved = references.Where(reference => reference.InstrumentId is not null).Select(reference => reference.RefId);
        await outbox.EnqueueAsync(
            batchId,
            // The item may have gone out before without some instrument, and the new event must not look like that one.
            isReplay ? $"{position}\n{string.Join('\n', resolved)}" : $"{position}",
            new EnrichmentReceived(
                source.SourceId,
                type,
                item.SchemaVersion,
                item.ItemKey,
                item.Operation,
                mode.ToString(),
                references,
                item.ObservedAt,
                item.Payload),
            cancellationToken);
        return new EnrichmentOutcome(null, null, missing);
    }

    private static SourceMode ModeOf(SourceProfile source, string type, IEnumerable<ReferenceMatch.Found> found) =>
        ScopeDecider.DecideEnrichment(source, type, found.Select(match => match.Kind).Distinct().ToArray());

    private EnrichmentOutcome OffForTheClass(string batchId, SourceProfile source, EnrichmentSubmission item, string type) =>
        Discard(batchId, source, item, type, IngestSkipReasons.ScopeOff, "the source is Off for the type and the class of the instruments");

    private EnrichmentOutcome Ambiguous(
        string batchId, SourceProfile source, EnrichmentSubmission item, string type, EnrichmentReference reference) =>
        Discard(batchId, source, item, type, IngestSkipReasons.Quarantined, $"reference {reference.RefId} is ambiguous");

    private EnrichmentOutcome Discard(
        string batchId,
        SourceProfile source,
        EnrichmentSubmission item,
        string? type,
        string reason,
        string detail,
        IReadOnlyList<NormalizedIdentifier>? missing = null)
    {
        // An unregistered name comes from the producer and would grow the metric without limit.
        Discarded.Add(
            1,
            new KeyValuePair<string, object?>("source.id", source.SourceId),
            new KeyValuePair<string, object?>("enrichment.type", type ?? "unregistered"),
            new KeyValuePair<string, object?>("reason", reason));
        logger.LogInformation(
            "Batch {BatchId}: enrichment item {ItemKey} of type {Type} not published. {Reason}: {Detail}.",
            batchId,
            item.ItemKey,
            item.Type,
            reason,
            detail);
        return new EnrichmentOutcome(reason, detail, missing ?? []);
    }

    private static NormalizedIdentifier[] IdentifiersOf(EnrichmentReference reference) =>
        reference.Identifiers
            .Select(identifier => new NormalizedIdentifier(
                Enum.Parse<IdentifierType>(identifier.Type), identifier.Value, null, identifier.Venue, null, null))
            .ToArray();
}
