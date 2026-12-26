using System.Diagnostics.Metrics;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Pending;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using Npgsql;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Lê o raw gravado, aplica o mapper e o perfil da fonte, resolve a identidade e publica <c>instrument.candidate</c>.
/// A Fase 0 só tem match exato da cascata: o score é 1 quando há instrumento e 0 na pendência.
/// Campo ativo de fonte que não cria instrumento vai para aprovação na esteira, em vez de virar candidate.
/// Item de enriquecimento segue pelo <see cref="EnrichmentProcessor"/>, sem virar candidate.
/// Item que o mapeador descarta não vira candidate: o motivo fica no log e no resumo do lote (<see cref="NormalizedBatch.Summary"/>).
/// O mesmo vale para o item com dado que o cadastro não aceita. Falha de infraestrutura ou do lote inteiro sobe,
/// para o lote ser repetido.
/// </summary>
public sealed class CandidateProcessor(
    IRawStorage storage,
    MapperRegistry mappers,
    IdentityResolver identity,
    IRegistryCollection<SourceProfile> profiles,
    ICandidatePublisher publisher,
    EnrichmentProcessor enrichment,
    PendingReferenceStore pendings,
    TimeProvider time,
    ILogger<CandidateProcessor> logger)
{
    private static readonly Meter Meter = new("InstrumentManager.Normalizer");
    private static readonly Counter<long> ScopeClaimsDiscarded =
        Meter.CreateCounter<long>("normalizer.scope.claims.discarded");

    public async Task<NormalizedBatch> HandleAsync(
        StoredBatch batch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);

        // Read once: the whole batch uses the same profile, and a batch without one fails before touching any item.
        var config = profiles.Find(batch.SourceId)
            ?? throw new InvalidOperationException($"No source profile is registered for '{batch.SourceId}'.");
        var profile = config.Current;
        var payload = await ReadAsync(batch, cancellationToken);
        var raw = new RawEnvelope(
            batch.SourceId,
            batch.BatchId,
            batch.Format,
            payload,
            batch.RecordedAt,
            null,
            new Dictionary<string, string>());

        var published = new List<EventEnvelope<InstrumentCandidate>>();
        var summary = new BatchSummary();
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var ready = new SortedList<int, ReadyItem>();
        // The current line of each instrument goes first, so the older ones find it already taken.
        var results = mappers.Require(raw.Format).Map(raw, today)
            .Index()
            .OrderByDescending(entry => entry.Item.ClaimSet?.Line, TradingLine.Recency);
        foreach (var (position, result) in results)
        {
            if (result.Enrichment is { } submission)
            {
                await ProcessEnrichmentAsync(batch, position, submission, profile, summary, cancellationToken);
                continue;
            }

            if (result.ClaimSet is null)
            {
                LogSkipped(batch, result);
                summary.Skipped(SkipReasonOf(result), null, result.Reason ?? "");
                if (result.Discard is MappingDiscard.Quarantined)
                {
                    var reason = result.Reason
                        ?? throw new InvalidOperationException("Quarantined mapping result has no reason.");
                    await identity.QuarantineAsync(
                        profile,
                        reason,
                        cancellationToken);
                }
                continue;
            }

            try
            {
                if (await PrepareItemAsync(batch, result.ClaimSet, profile, summary, cancellationToken) is { } item)
                    ready.Add(position, item);
            }
            catch (Exception exception) when (IsItemError(exception))
            {
                Reject(batch, Subject(result.ClaimSet), result.ClaimSet.Kind.ToString(), exception, summary);
            }
        }

        // Only now: the Master copies the aliases when it applies a candidate, and older lines add theirs above.
        // Back in the order of the payload.
        foreach (var item in ready.Values)
        {
            try
            {
                if (await PublishItemAsync(batch, item, profile, summary, cancellationToken) is { } candidate)
                    published.Add(candidate);
            }
            catch (Exception exception) when (IsItemError(exception))
            {
                Reject(batch, item.Candidate.Subject, item.ClaimSet.Kind.ToString(), exception, summary);
            }
        }

        return new NormalizedBatch(published, summary.Build(batch, config.Version));
    }

    private async Task ProcessEnrichmentAsync(
        StoredBatch batch,
        int position,
        EnrichmentSubmission submission,
        SourceProfile profile,
        BatchSummary summary,
        CancellationToken cancellationToken)
    {
        var subject = $"{submission.Type}:{submission.ItemKey}";
        try
        {
            var outcome = await enrichment.HandleAsync(batch.BatchId, position, submission, profile, cancellationToken);
            if (outcome.SkipReason is { } reason)
                summary.Skipped(reason, kind: null, $"{subject}: {outcome.Detail}");
            else
                summary.EnrichmentPublished();
        }
        catch (Exception exception) when (IsItemError(exception))
        {
            Reject(batch, subject, kind: null, exception, summary);
        }
    }

    /// <summary>
    /// Resolves the identity of one mapped item. Null when the item was skipped, with the reason in the summary.
    /// </summary>
    private async Task<ReadyItem?> PrepareItemAsync(
        StoredBatch batch,
        InstrumentClaimSet claimSet,
        SourceProfile profile,
        BatchSummary summary,
        CancellationToken cancellationToken)
    {
        var claims = ApplyScope(batch, claimSet, profile);
        if (claims.Count == 0)
        {
            logger.LogInformation(
                "Batch {BatchId}: item ignored as out of scope by source profile. Kind {Kind}; all claims resolved to Off.",
                batch.BatchId,
                claimSet.Kind);
            summary.Skipped(IngestSkipReasons.ScopeOff, claimSet.Kind.ToString(), Subject(claimSet));
            return null;
        }

        var decision = await ResolveAsync(claimSet, profile, cancellationToken);
        if (decision is IdentityDecision.Quarantined)
        {
            summary.Skipped(IngestSkipReasons.Quarantined, claimSet.Kind.ToString(), Subject(claimSet));
            return null;
        }

        if (claimSet.Line is { } line
            && decision is IdentityDecision.Resolved resolved
            && !await identity.TakeLineAsync(resolved.InstrumentId, profile, line, cancellationToken))
        {
            summary.Skipped(IngestSkipReasons.SupersededLine, claimSet.Kind.ToString(), $"{Subject(claimSet)}: {line.Id}");
            return null;
        }

        return new ReadyItem(claimSet, ToEnvelope(batch, claimSet, profile, claims, decision));
    }

    /// <summary>
    /// Sends one resolved item on and records it in the summary. Null when no candidate came out, because everything in
    /// it needs approval.
    /// </summary>
    private async Task<EventEnvelope<InstrumentCandidate>?> PublishItemAsync(
        StoredBatch batch,
        ReadyItem item,
        SourceProfile profile,
        BatchSummary summary,
        CancellationToken cancellationToken)
    {
        var (claimSet, candidate) = item;
        var direct = await SendAsync(batch.BatchId, candidate, claimSet.Kind, profile, summary, cancellationToken);
        await SettlePendingAsync(batch, claimSet, profile, candidate, cancellationToken);
        return direct;
    }

    /// <summary>
    /// The fields that need approval go to the enrichment pipeline, and the others to the Master. Without an instrument
    /// the first ones only wait for it.
    /// </summary>
    private async Task<EventEnvelope<InstrumentCandidate>?> SendAsync(
        string batchId,
        EventEnvelope<InstrumentCandidate> candidate,
        InstrumentKind kind,
        SourceProfile profile,
        BatchSummary? summary,
        CancellationToken cancellationToken)
    {
        var claims = candidate.Data.Claims.ToLookup(claim => profile.ClaimsNeedEnrichment(Enum.Parse<SourceMode>(claim.Mode)));
        var forApproval = claims[true].ToArray();
        if (forApproval.Length > 0 && Guid.TryParse(candidate.Data.InstrumentId, out var instrumentId))
        {
            var instrument = new ReferenceMatch.Found(instrumentId, kind);
            if (await enrichment.SendClaimsAsync(
                    batchId, candidate.Subject, profile, instrument, forApproval, candidate.Data.ObservedAt, cancellationToken))
                summary?.EnrichmentPublished();
            else
                summary?.Skipped(IngestSkipReasons.UnregisteredType, kind.ToString(), candidate.Subject);
        }
        else if (forApproval.Length > 0)
        {
            summary?.Skipped(IngestSkipReasons.PendingReference, kind.ToString(), candidate.Subject);
        }

        var direct = claims[false].ToArray();
        if (direct.Length == 0)
            return null;

        candidate = candidate with { Data = candidate.Data with { Claims = direct } };
        await publisher.PublishAsync(candidate, cancellationToken);
        summary?.Published();
        return candidate;
    }

    /// <summary>
    /// A candidate without an instrument waits for it. One that has it takes the place of an older one that waited.
    /// A source that creates instruments never waits.
    /// </summary>
    private async Task SettlePendingAsync(
        StoredBatch batch,
        InstrumentClaimSet claimSet,
        SourceProfile profile,
        EventEnvelope<InstrumentCandidate> candidate,
        CancellationToken cancellationToken)
    {
        if (profile.CanCreateInstruments)
            return;

        var key = new PendingKey(profile.SourceId, PendingKey.Candidate, candidate.Subject);
        if (candidate.Data.InstrumentId is not null)
        {
            await pendings.ReleaseAsync(key, claimSet.ObservedAt, cancellationToken);
            return;
        }

        var request = ToRequest(claimSet);
        await pendings.HoldAsync(
            profile,
            new PendingItem(
                key,
                request.Identifiers,
                claimSet.ObservedAt,
                Required: true,
                claimSet.Kind,
                new HeldCandidate(batch.BatchId, request, candidate)),
            cancellationToken);
    }

    /// <summary>Publishes a candidate that was held, if its instrument exists now. The caller settles the pending row.</summary>
    /// <returns>False when the instrument is still missing.</returns>
    public async Task<bool> ReplayAsync(HeldCandidate held, SourceProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(profile);

        // The profile may have changed while the item waited.
        var claims = held.Candidate.Data.Claims
            .Select(claim => claim with { Mode = ScopeDecider.Decide(profile, held.Request.Kind, claim.Path).ToString() })
            .Where(claim => claim.Mode != nameof(SourceMode.Off))
            .ToArray();
        if (claims.Length == 0)
            return true;

        var decision = await identity.ResolveAsync(held.Request, profile, cancellationToken);
        if (decision is IdentityDecision.Unresolved)
            return false;
        if (decision is not IdentityDecision.Resolved resolved)
            return true;

        await SendAsync(
            held.BatchId,
            held.Candidate with
            {
                EventId = CandidateEventId.ForResolved(held.BatchId, held.Candidate.Subject),
                OccurredAt = time.GetUtcNow(),
                Data = held.Candidate.Data with { InstrumentId = resolved.InstrumentId.ToString(), MatchScore = 1d, Claims = claims },
            },
            held.Request.Kind,
            profile,
            summary: null,
            cancellationToken);
        return true;
    }

    private async Task<IdentityDecision> ResolveAsync(
        InstrumentClaimSet claimSet,
        SourceProfile source,
        CancellationToken cancellationToken)
    {
        try
        {
            return await identity.ResolveAsync(ToRequest(claimSet), source, cancellationToken);
        }
        catch (ArgumentException exception)
        {
            // The domain refuses the item: no identifier, blank name, or a class without an identity cascade.
            throw new InvalidItemException(exception.Message, exception);
        }
    }

    /// <summary>
    /// Only errors caused by the item's own data: an invalid item, or a value PostgreSQL refuses.
    /// Anything else could be an outage, and rejecting the item would lose it.
    /// </summary>
    private static bool IsItemError(Exception exception) => exception switch
    {
        InvalidItemException => true,
        PostgresException postgres => ItemErrors.IsRefusedData(postgres),
        _ => false,
    };

    private void Reject(StoredBatch batch, string subject, string? kind, Exception exception, BatchSummary summary)
    {
        var reason = exception is PostgresException postgres ? postgres.MessageText : exception.Message;
        logger.LogWarning(exception, "Batch {BatchId}: item {Subject} rejected.", batch.BatchId, subject);
        summary.Skipped(IngestSkipReasons.Unmapped, kind, $"{subject}: {reason}");
    }

    private static string SkipReasonOf(MappingResult result) =>
        result.Discard switch
        {
            MappingDiscard.Quarantined => IngestSkipReasons.Quarantined,
            MappingDiscard.OutOfScope => IngestSkipReasons.MapperOutOfScope,
            _ => IngestSkipReasons.Unmapped,
        };

    private void LogSkipped(StoredBatch batch, MappingResult result)
    {
        if (result.Discard is MappingDiscard.OutOfScope)
            logger.LogInformation("Batch {BatchId}: item ignored as out of scope. Reason: {Reason}", batch.BatchId, result.Reason);
        else
            logger.LogWarning("Batch {BatchId}: item could not be mapped. Reason: {Reason}", batch.BatchId, result.Reason);
    }

    private async Task<byte[]> ReadAsync(StoredBatch batch, CancellationToken cancellationToken)
    {
        var payload = (await storage.GetAsync(batch.ObjectUri, cancellationToken)).ToArray();
        var hash = ContentHash.Sha256Hex(payload);
        if (!string.Equals(hash, ContentHash.Normalize(batch.Hash), StringComparison.Ordinal))
            throw new InvalidOperationException($"O objeto do lote {batch.BatchId} não confere com o hash.");

        return payload;
    }

    private IReadOnlyList<CandidateClaim> ApplyScope(
        StoredBatch batch,
        InstrumentClaimSet claimSet,
        SourceProfile profile)
    {
        var claims = new List<CandidateClaim>(claimSet.Claims.Count);
        foreach (var claim in claimSet.Claims)
        {
            var mode = ScopeDecider.Decide(profile, claimSet.Kind, claim.Path);
            if (mode is SourceMode.Off)
            {
                ScopeClaimsDiscarded.Add(
                    1,
                    new KeyValuePair<string, object?>("source.id", batch.SourceId),
                    new KeyValuePair<string, object?>("instrument.kind", claimSet.Kind.ToString()));
                logger.LogInformation(
                    "Batch {BatchId}: claim {Path} ignored because its source profile mode is Off for kind {Kind}.",
                    batch.BatchId,
                    claim.Path,
                    claimSet.Kind);
                continue;
            }

            claims.Add(new CandidateClaim(
                claim.Path,
                claim.Value.Clone(),
                claim.ValidFrom,
                claim.Confidence,
                mode.ToString()));
        }

        return claims;
    }

    private EventEnvelope<InstrumentCandidate> ToEnvelope(
        StoredBatch batch,
        InstrumentClaimSet claimSet,
        SourceProfile source,
        IReadOnlyList<CandidateClaim> claims,
        IdentityDecision decision)
    {
        var instrumentId = decision is IdentityDecision.Resolved resolved
            ? resolved.InstrumentId.ToString()
            : null;

        var subject = Subject(claimSet);
        return new EventEnvelope<InstrumentCandidate>(
            CandidateEventId.For(batch.BatchId, subject),
            EventTypes.InstrumentCandidate,
            1,
            subject,
            time.GetUtcNow(),
            batch.BatchId,
            null,
            new InstrumentCandidate(
                instrumentId,
                source.SourceId,
                claimSet.ObservedAt,
                instrumentId is null ? 0d : 1d,
                claims,
                claimSet.Identifiers
                    .Select(identifier => new CandidateIdentifier(identifier.Type.ToString(), identifier.Value, source.SourceId))
                    .ToArray()));
    }

    private static IdentityRequest ToRequest(InstrumentClaimSet claimSet)
    {
        var identifiers = claimSet.NormalizedIdentifiers();

        return new IdentityRequest(
            claimSet.Kind,
            Required(claimSet, "name"),
            Required(claimSet, "currency"),
            null,
            identifiers.FirstOrDefault(identifier => identifier.Type == IdentifierType.ISIN)?.Value,
            Text(claimSet, "equity.shareClass"),
            null,
            Text(claimSet, "segment"),
            identifiers,
            Text(claimSet, "marketClassification"));
    }

    private static string Subject(InstrumentClaimSet claimSet)
    {
        IdentifierType[] preference =
        [
            IdentifierType.TICKER,
            IdentifierType.CETIP_CODE,
            IdentifierType.B3_SECURITY_ID,
            IdentifierType.ISIN,
            IdentifierType.VENDOR_ID,
        ];

        foreach (var type in preference)
        {
            var found = claimSet.Identifiers.FirstOrDefault(identifier => identifier.Type == type);
            if (found is not null)
                return $"{type}:{found.Value}";
        }

        return claimSet.Kind.ToString();
    }

    private static string Required(InstrumentClaimSet claimSet, string path) =>
        Text(claimSet, path) ?? throw new InvalidItemException($"Claim {path} ausente.");

    private static string? Text(InstrumentClaimSet claimSet, string path)
    {
        var claim = claimSet.Claims.FirstOrDefault(item => item.Path == path);
        return claim?.Value.ValueKind == JsonValueKind.String ? claim.Value.GetString() : null;
    }

    private sealed record ReadyItem(InstrumentClaimSet ClaimSet, EventEnvelope<InstrumentCandidate> Candidate);

    /// <summary>The item was mapped but lacks what the identity resolution requires.</summary>
    private sealed class InvalidItemException(string message, Exception? inner = null) : Exception(message, inner);
}
