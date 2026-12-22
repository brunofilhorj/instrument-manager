using System.Diagnostics.Metrics;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Sources.Nelogica;
using Npgsql;
using Microsoft.Extensions.DependencyInjection;
using SourceCapabilities = InstrumentManager.Normalizer.Identity.SourceCapabilities;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Lê o raw gravado, aplica o mapper e o perfil da fonte, resolve a identidade e publica <c>instrument.candidate</c>.
/// A Fase 0 só tem match exato da cascata: o score é 1 quando há instrumento e 0 na pendência.
/// Item que o mapeador descarta não vira candidate: o motivo fica no log e no resumo do lote (<see cref="NormalizedBatch.Summary"/>).
/// O mesmo vale para o item com dado que o cadastro não aceita. Falha de infraestrutura ou do lote inteiro sobe,
/// para o lote ser repetido.
/// </summary>
public sealed class CandidateProcessor(
    IRawStorage storage,
    InoaMapper inoaMapper,
    NelogicaMapper nelogicaMapper,
    IdentityResolver identity,
    [FromKeyedServices(KnownSources.Inoa)] IRegistryConfig<SourceProfile> inoaProfile,
    [FromKeyedServices(KnownSources.Nelogica)] IRegistryConfig<SourceProfile> nelogicaProfile,
    ICandidatePublisher publisher,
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
        foreach (var result in MapResults(raw))
        {
            if (result.ClaimSet is null)
            {
                LogSkipped(batch, result);
                summary.Skipped(SkipReasonOf(result), null, result.Reason ?? "");
                if (result.Quarantined)
                {
                    var reason = result.Reason
                        ?? throw new InvalidOperationException("Quarantined mapping result has no reason.");
                    await identity.QuarantineAsync(
                        new SourceCapabilities(batch.SourceId, false, false),
                        reason,
                        cancellationToken);
                }
                continue;
            }

            var profile = ProfileFor(batch.SourceId);
            try
            {
                var candidate = await ProcessItemAsync(batch, result.ClaimSet, profile, summary, cancellationToken);
                if (candidate is null)
                    continue;

                published.Add(candidate);
                summary.Published();
            }
            catch (Exception exception) when (IsItemError(exception))
            {
                Reject(batch, result.ClaimSet, exception, summary);
            }
        }

        return new NormalizedBatch(published, summary.Build(batch, ConfigFor(batch.SourceId)?.Version));
    }

    /// <summary>Publishes the candidate of one mapped item. Null when the item was skipped, already in the summary.</summary>
    private async Task<EventEnvelope<InstrumentCandidate>?> ProcessItemAsync(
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

        var source = SourceOf(batch.SourceId, profile);
        var decision = await ResolveAsync(claimSet, source, cancellationToken);
        if (decision is IdentityDecision.Quarantined)
        {
            summary.Skipped(IngestSkipReasons.Quarantined, claimSet.Kind.ToString(), Subject(claimSet));
            return null;
        }

        var candidate = ToEnvelope(batch, claimSet, source, claims, decision);
        await publisher.PublishAsync(candidate, cancellationToken);
        return candidate;
    }

    private async Task<IdentityDecision> ResolveAsync(
        InstrumentClaimSet claimSet,
        SourceCapabilities source,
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
    /// Only errors caused by the item's own data: an invalid item, or a value PostgreSQL refuses (classes 22 and 23).
    /// Anything else could be an outage, and rejecting the item would lose it. A unique violation is a race, so it retries.
    /// </summary>
    private static bool IsItemError(Exception exception) => exception switch
    {
        InvalidItemException => true,
        PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } => false,
        PostgresException postgres => postgres.SqlState.StartsWith("22", StringComparison.Ordinal)
            || postgres.SqlState.StartsWith("23", StringComparison.Ordinal),
        _ => false,
    };

    private void Reject(StoredBatch batch, InstrumentClaimSet claimSet, Exception exception, BatchSummary summary)
    {
        var subject = Subject(claimSet);
        var reason = exception is PostgresException postgres ? postgres.MessageText : exception.Message;
        logger.LogWarning(exception, "Batch {BatchId}: item {Subject} rejected.", batch.BatchId, subject);
        summary.Skipped(IngestSkipReasons.Unmapped, claimSet.Kind.ToString(), $"{subject}: {reason}");
    }

    private static string SkipReasonOf(MappingResult result) =>
        result.Quarantined ? IngestSkipReasons.Quarantined
        : result.OutOfScope ? IngestSkipReasons.MapperOutOfScope
        : IngestSkipReasons.Unmapped;

    private void LogSkipped(StoredBatch batch, MappingResult result)
    {
        if (result.OutOfScope)
            logger.LogInformation("Batch {BatchId}: item ignored as out of scope. Reason: {Reason}", batch.BatchId, result.Reason);
        else
            logger.LogWarning("Batch {BatchId}: item could not be mapped. Reason: {Reason}", batch.BatchId, result.Reason);
    }

    private IEnumerable<MappingResult> MapResults(RawEnvelope raw) => raw.Format switch
    {
        InoaFormats.Json => inoaMapper.MapResults(raw)
            .Select(result => new MappingResult(result.ClaimSet, result.Reason, result.OutOfScope, false)),
        NelogicaFormats.Json => nelogicaMapper.MapResults(raw)
            .Select(result => new MappingResult(result.ClaimSet, result.Reason, false, result.Quarantined)),
        _ => throw new InvalidOperationException($"Format {raw.Format} has no mapper."),
    };

    private SourceProfile ProfileFor(string sourceId) =>
        ConfigFor(sourceId)?.Current
        ?? throw new InvalidOperationException($"No source profile is registered for '{sourceId}'.");

    private IRegistryConfig<SourceProfile>? ConfigFor(string sourceId) => sourceId.ToLowerInvariant() switch
    {
        KnownSources.Inoa => inoaProfile,
        KnownSources.Nelogica => nelogicaProfile,
        _ => null,
    };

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
        SourceCapabilities source,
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
                source.SourceSystem,
                claimSet.ObservedAt,
                instrumentId is null ? 0d : 1d,
                claims,
                claimSet.Identifiers
                    .Select(identifier => new CandidateIdentifier(identifier.Type.ToString(), identifier.Value, source.SourceSystem))
                    .ToArray()));
    }

    private static IdentityRequest ToRequest(InstrumentClaimSet claimSet)
    {
        var identifiers = claimSet.Identifiers
            .Select(identifier => new NormalizedIdentifier(identifier.Type, identifier.Value, null, identifier.Venue, null, null))
            .ToArray();

        return new IdentityRequest(
            claimSet.Kind,
            Required(claimSet, "name"),
            Required(claimSet, "currency"),
            null,
            identifiers.FirstOrDefault(identifier => identifier.Type == IdentifierType.ISIN)?.Value,
            Text(claimSet, "equity.shareClass"),
            null,
            Text(claimSet, "segment"),
            identifiers);
    }

    private static SourceCapabilities SourceOf(string sourceId, SourceProfile profile)
    {
        if (!sourceId.Equals(profile.SourceId, StringComparison.OrdinalIgnoreCase))
            return new SourceCapabilities(sourceId, CanCreateInstruments: false, CanAddAliases: false);

        var canAddAliases = sourceId.Equals(SourceCapabilities.Inoa.SourceSystem, StringComparison.OrdinalIgnoreCase);
        return new SourceCapabilities(profile.SourceId, profile.CanCreateInstruments, canAddAliases);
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

    /// <summary>The item was mapped but lacks what the identity resolution requires.</summary>
    private sealed class InvalidItemException(string message, Exception? inner = null) : Exception(message, inner);

    private sealed record MappingResult(
        InstrumentClaimSet? ClaimSet,
        string? Reason,
        bool OutOfScope,
        bool Quarantined);
}
