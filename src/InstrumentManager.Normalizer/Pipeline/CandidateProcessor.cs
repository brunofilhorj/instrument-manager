using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;
using SourceProfile = InstrumentManager.Normalizer.Identity.SourceCapabilities;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Lê o raw gravado, mapeia o Inoa, resolve a identidade e publica <c>instrument.candidate</c>.
/// A Fase 0 só tem match exato da cascata: o score é 1 quando há instrumento e 0 na pendência.
/// Item que o mapeador descarta não vira candidate, mas o motivo fica no log do lote.
/// </summary>
public sealed class CandidateProcessor(
    IRawStorage storage,
    InoaMapper mapper,
    IdentityResolver identity,
    ICandidatePublisher publisher,
    TimeProvider time,
    ILogger<CandidateProcessor> logger)
{
    public async Task<IReadOnlyList<EventEnvelope<InstrumentCandidate>>> HandleAsync(
        StoredBatch batch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (!string.Equals(batch.Format, InoaFormats.Json, StringComparison.Ordinal))
            throw new InvalidOperationException($"Formato {batch.Format} não tem mapeador.");

        var payload = await ReadAsync(batch, cancellationToken);
        var raw = new RawEnvelope(
            batch.SourceId,
            batch.BatchId,
            batch.Format,
            payload,
            batch.RecordedAt,
            null,
            new Dictionary<string, string>());

        var source = SourceOf(batch.SourceId);
        var published = new List<EventEnvelope<InstrumentCandidate>>();
        foreach (var result in mapper.MapResults(raw))
        {
            if (result.ClaimSet is null)
            {
                LogSkipped(batch, result);
                continue;
            }

            var decision = await identity.ResolveAsync(ToRequest(result.ClaimSet), source, cancellationToken);
            if (decision is IdentityDecision.Quarantined)
                continue;

            var candidate = ToEnvelope(batch, result.ClaimSet, source, decision);
            await publisher.PublishAsync(candidate, cancellationToken);
            published.Add(candidate);
        }

        return published;
    }

    private void LogSkipped(StoredBatch batch, InoaMapResult result)
    {
        if (result.OutOfScope)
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

    private EventEnvelope<InstrumentCandidate> ToEnvelope(
        StoredBatch batch,
        InstrumentClaimSet claimSet,
        SourceProfile source,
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
                claimSet.Claims
                    .Select(claim => new CandidateClaim(claim.Path, claim.Value.Clone(), claim.ValidFrom, claim.Confidence))
                    .ToArray(),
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

    private static SourceProfile SourceOf(string sourceId) =>
        sourceId.Equals(SourceProfile.Inoa.SourceSystem, StringComparison.OrdinalIgnoreCase)
            ? SourceProfile.Inoa
            : new SourceProfile(sourceId, CanCreateInstruments: false, CanAddAliases: false);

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
        Text(claimSet, path) ?? throw new InvalidOperationException($"Claim {path} ausente.");

    private static string? Text(InstrumentClaimSet claimSet, string path)
    {
        var claim = claimSet.Claims.FirstOrDefault(item => item.Path == path);
        return claim?.Value.ValueKind == JsonValueKind.String ? claim.Value.GetString() : null;
    }
}
