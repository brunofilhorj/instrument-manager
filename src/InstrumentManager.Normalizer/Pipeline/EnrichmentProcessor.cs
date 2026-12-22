using System.Diagnostics.Metrics;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Outbox;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Takes one enrichment item to the Enrichment host: checks the type and the scope of the source, finds the
/// instruments it cites and queues <c>enrichment.received</c>. The content is not looked at here, and no instrument
/// is ever created.
/// </summary>
public sealed class EnrichmentProcessor(
    IRegistryCollection<EnrichmentType> types,
    IdentityResolver identity,
    EnrichmentOutbox outbox,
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
            if (reference.Required && match is not ReferenceMatch.Found)
                return Unresolved(batchId, source, item, type, reference, match);

            matches.Add((reference, match));
        }

        var found = matches.Select(entry => entry.Match).OfType<ReferenceMatch.Found>().ToArray();
        var mode = ScopeDecider.DecideEnrichment(source, type, found.Select(match => match.Kind).Distinct().ToArray());
        if (mode is SourceMode.Off)
            return Discard(batchId, source, item, type, IngestSkipReasons.ScopeOff, "the source is Off for the type and the class of the instruments");

        var references = new List<ResolvedReference>(matches.Count);
        foreach (var (reference, match) in matches)
        {
            // Only now, so that a source that is Off adds no alias.
            var linked = match is ReferenceMatch.Found known
                ? await identity.LinkReferenceAsync(IdentifiersOf(reference), source, known, cancellationToken)
                : match;
            if (reference.Required && linked is not ReferenceMatch.Found)
                return Unresolved(batchId, source, item, type, reference, linked);

            var instrument = linked as ReferenceMatch.Found;
            references.Add(new ResolvedReference(
                reference.RefId, reference.Required, instrument?.InstrumentId.ToString(), instrument?.Kind.ToString()));
        }

        await outbox.EnqueueAsync(
            batchId,
            position,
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
        return EnrichmentOutcome.Published;
    }

    private EnrichmentOutcome Unresolved(
        string batchId, SourceProfile source, EnrichmentSubmission item, string type, EnrichmentReference reference, ReferenceMatch match) =>
        match is ReferenceMatch.Quarantined
            ? Discard(batchId, source, item, type, IngestSkipReasons.Quarantined, $"reference {reference.RefId} is ambiguous")
            : Discard(batchId, source, item, type, IngestSkipReasons.PendingReference, $"reference {reference.RefId} has no instrument");

    private EnrichmentOutcome Discard(
        string batchId, SourceProfile source, EnrichmentSubmission item, string? type, string reason, string detail)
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
        return new EnrichmentOutcome(reason, detail);
    }

    private static NormalizedIdentifier[] IdentifiersOf(EnrichmentReference reference) =>
        reference.Identifiers
            .Select(identifier => new NormalizedIdentifier(
                Enum.Parse<IdentifierType>(identifier.Type), identifier.Value, null, identifier.Venue, null, null))
            .ToArray();
}
