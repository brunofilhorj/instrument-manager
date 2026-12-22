using System.Diagnostics.Metrics;
using System.Text.Json;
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
    ICandidatePublisher candidates,
    TimeProvider time,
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

    /// <summary>
    /// Sends the active fields of a source that does not create instruments, which only become claims after approval.
    /// </summary>
    /// <param name="itemKey">What identifies the instrument in the source, so that a new batch follows the previous one.</param>
    /// <returns>False when the type for these fields is not registered.</returns>
    public async Task<bool> SendClaimsAsync(
        string batchId,
        string itemKey,
        SourceProfile source,
        ReferenceMatch.Found instrument,
        IReadOnlyList<CandidateClaim> claims,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(instrument);
        ArgumentNullException.ThrowIfNull(claims);
        if (types.Find(RegistryDefaults.InstrumentAttributes.Name)?.Current is not { } type)
            return false;

        await outbox.EnqueueAsync(
            batchId,
            $"claims\n{itemKey}",
            new EnrichmentReceived(
                source.SourceId,
                type.Name,
                type.Version,
                itemKey,
                EnrichmentOperation.Upsert,
                nameof(SourceMode.Active),
                [new ResolvedReference("instrument", Required: true, instrument.InstrumentId.ToString(), instrument.Kind.ToString())],
                observedAt,
                MapOf(claims)),
            cancellationToken);
        return true;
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
        var registered = types.Find(item.Type)?.Current;
        if (registered is null)
            return Discard(batchId, source, item, type: null, IngestSkipReasons.UnregisteredType, "the type is not registered");

        var type = registered.Name;
        var isClaims = registered.Destination is EnrichmentDestination.Claims;
        if (isClaims && (item.Operation is EnrichmentOperation.Close || item.Payload.ValueKind is not JsonValueKind.Object))
            return Discard(batchId, source, item, type, IngestSkipReasons.Unmapped, "the content must map field paths to values");
        if (!isClaims && !ScopeDecider.ReleasesEnrichment(source, type))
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
            if (found.Length > 0 && ReleaseOf(source, registered, item, found).Mode is SourceMode.Off)
                return OffForTheClass(batchId, source, item, type);

            return Discard(batchId, source, item, type, IngestSkipReasons.PendingReference, $"reference {required.RefId} has no instrument", missing);
        }

        var release = ReleaseOf(source, registered, item, found);
        if (release.Mode is SourceMode.Off)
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

        await CompareAsync(batchId, item, source, type, references, release.ShadowClaims, cancellationToken);
        if (isClaims && release.Mode is not SourceMode.Active)
            return new EnrichmentOutcome(null, null, missing);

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
                release.Mode.ToString(),
                references,
                item.ObservedAt,
                release.Payload),
            cancellationToken);
        return new EnrichmentOutcome(null, null, missing);
    }

    /// <summary>
    /// What the profile of the source lets through. Fields of the registry have a target per path, so one item may be
    /// split: the active ones go on for approval and the Shadow ones are only compared.
    /// </summary>
    private static Release ReleaseOf(
        SourceProfile source, EnrichmentType type, EnrichmentSubmission item, IEnumerable<ReferenceMatch.Found> found)
    {
        var kinds = found.Select(match => match.Kind).Distinct().ToArray();
        if (type.Destination is not EnrichmentDestination.Claims)
            return new Release(ScopeDecider.DecideEnrichment(source, type.Name, kinds), item.Payload, []);

        var claims = item.Payload.EnumerateObject()
            .Where(field => !string.IsNullOrWhiteSpace(field.Name))
            .Select(field => new CandidateClaim(
                field.Name, field.Value, null, null, ScopeDecider.DecideForAll(source, kinds, field.Name).ToString()))
            .ToLookup(claim => claim.Mode);
        var active = claims[nameof(SourceMode.Active)].ToArray();
        var shadow = claims[nameof(SourceMode.Shadow)].ToArray();
        var mode = active.Length > 0 ? SourceMode.Active : shadow.Length > 0 ? SourceMode.Shadow : SourceMode.Off;
        return new Release(mode, MapOf(active), shadow);
    }

    /// <summary>Shadow fields go straight to the comparison in the Master, as those of any mapped source.</summary>
    private async Task CompareAsync(
        string batchId,
        EnrichmentSubmission item,
        SourceProfile source,
        string type,
        IReadOnlyList<ResolvedReference> references,
        IReadOnlyList<CandidateClaim> claims,
        CancellationToken cancellationToken)
    {
        if (claims.Count == 0)
            return;

        foreach (var instrumentId in references.Select(reference => reference.InstrumentId).OfType<string>().Distinct())
        {
            var subject = $"{source.SourceId}:{type}:{item.ItemKey}:{instrumentId}";
            await candidates.PublishAsync(
                new EventEnvelope<InstrumentCandidate>(
                    CandidateEventId.For(batchId, subject),
                    EventTypes.InstrumentCandidate,
                    1,
                    subject,
                    time.GetUtcNow(),
                    batchId,
                    null,
                    new InstrumentCandidate(instrumentId, source.SourceId, item.ObservedAt, 1d, claims, [])),
                cancellationToken);
        }
    }

    private static JsonElement MapOf(IEnumerable<CandidateClaim> claims)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var claim in claims)
            map[claim.Path] = claim.Value;
        return JsonSerializer.SerializeToElement(map);
    }

    private sealed record Release(SourceMode Mode, JsonElement Payload, IReadOnlyList<CandidateClaim> ShadowClaims);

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
