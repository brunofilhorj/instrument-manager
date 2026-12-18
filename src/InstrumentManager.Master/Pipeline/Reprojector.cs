using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Normalizer.Identity;
using SourceProfile = InstrumentManager.Normalizer.Identity.SourceCapabilities;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Sources.Nelogica;
using Npgsql;
using ScopeDecider = InstrumentManager.Domain.Registry.ScopeDecider;
using SourceMode = InstrumentManager.Domain.Registry.SourceMode;
using SourceProfileConfig = InstrumentManager.Domain.Registry.SourceProfile;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Relê um lote do Landing, mapeia os claims que já estão no payload e reaplica a survivorship.
/// </summary>
public sealed class Reprojector(
    NpgsqlDataSource dataSource,
    IRawStorage storage,
    RawBatchStore batches,
    IdentityResolver identity,
    CandidateApplier applier,
    TimeProvider time)
{
    public async Task<ReprojectResult> ReplayInstrumentAsync(Guid instrumentId, CancellationToken cancellationToken)
    {
        var batchIds = await BatchesForAsync(instrumentId, cancellationToken);
        if (batchIds.Count == 0)
            throw new InvalidOperationException(
                $"Instrumento {instrumentId} não tem lote correlacionado. Use --batch com o id do Landing.");

        var applied = 0;
        var instruments = new HashSet<Guid>();
        foreach (var batchId in batchIds)
        {
            var result = await ReplayBatchAsync(batchId, instrumentId, cancellationToken);
            applied += result.Applied;
            foreach (var id in result.InstrumentIds)
                instruments.Add(id);
        }

        return new ReprojectResult(applied, instruments.ToArray());
    }

    public Task<ReprojectResult> ReplayBatchAsync(
        string batchId,
        Guid? onlyInstrumentId,
        CancellationToken cancellationToken) =>
        ReplayBatchAsync(batchId, onlyInstrumentId, null, cancellationToken);

    public async Task<ReprojectResult> ReplaySourceAsync(
        string sourceId,
        DateOnly? since,
        SourceProfileConfig sourceProfile,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(sourceProfile);
        if (!string.Equals(sourceId.Trim(), sourceProfile.SourceId, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The source profile does not match the requested source.", nameof(sourceProfile));

        await EnsureSchemaAsync(cancellationToken);
        var batchesForSource = await batches.FindBySourceAsync(sourceId, since, cancellationToken);
        var applied = 0;
        var instruments = new HashSet<Guid>();
        foreach (var batch in batchesForSource)
        {
            var result = await ReplayBatchAsync(batch.BatchId, null, sourceProfile, cancellationToken);
            applied += result.Applied;
            foreach (var instrumentId in result.InstrumentIds)
                instruments.Add(instrumentId);
        }

        return new ReprojectResult(applied, instruments.ToArray());
    }

    private async Task<ReprojectResult> ReplayBatchAsync(
        string batchId,
        Guid? onlyInstrumentId,
        SourceProfileConfig? sourceProfile,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(batchId))
            throw new ArgumentException("BatchId vazio.", nameof(batchId));

        await EnsureSchemaAsync(cancellationToken);
        var stored = await batches.FindAsync(batchId, cancellationToken)
            ?? throw new InvalidOperationException($"Lote {batchId} não está no Landing.");

        var payload = await storage.GetAsync(stored.ObjectUri, cancellationToken);
        using var document = JsonDocument.Parse(payload);
        var today = DateOnly.FromDateTime(stored.RecordedAt.UtcDateTime);
        var source = sourceProfile is null
            ? SourceOf(stored.SourceId)
            : SourceOf(stored.SourceId, sourceProfile);
        var applied = new List<Guid>();

        foreach (var set in Map(stored, document.RootElement, today))
        {
            var claims = ClaimsFor(set, sourceProfile);
            if (claims.Count == 0)
                continue;

            var instrumentId = await ResolveAsync(set, source, cancellationToken);
            if (onlyInstrumentId is not null && instrumentId != onlyInstrumentId)
                continue;

            var candidate = ToEnvelope(stored.BatchId, set, source, instrumentId, claims);
            await applier.ApplyAsync(candidate, cancellationToken);
            applied.Add(instrumentId);
        }

        return new ReprojectResult(applied.Count, applied.Distinct().ToArray());
    }

    private static IReadOnlyList<InstrumentClaimSet> Map(RawBatch batch, JsonElement payload, DateOnly today) =>
        batch.Format switch
        {
            InoaFormats.Json => InoaMapper.Map(payload, batch.RecordedAt, today),
            NelogicaFormats.Json => NelogicaMapper.Map(payload, batch.RecordedAt),
            _ => throw new InvalidOperationException($"Format {batch.Format} has no mapper."),
        };

    private static IReadOnlyList<CandidateClaim> ClaimsFor(
        InstrumentClaimSet set,
        SourceProfileConfig? sourceProfile)
    {
        var claims = new List<CandidateClaim>(set.Claims.Count);
        foreach (var claim in set.Claims)
        {
            var mode = sourceProfile is null
                ? SourceMode.Active
                : ScopeDecider.Decide(sourceProfile, set.Kind, claim.Path);
            if (mode is SourceMode.Off)
                continue;

            claims.Add(new CandidateClaim(
                claim.Path,
                claim.Value.Clone(),
                claim.ValidFrom,
                claim.Confidence,
                mode.ToString()));
        }

        return claims;
    }

    private async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await LandingSchema.ApplyAsync(connection, cancellationToken);
        await IdentitySchema.ApplyAsync(connection, cancellationToken);
        await NormalizerSchema.ApplyAsync(connection, cancellationToken);
        await MasterSchema.ApplyAsync(connection, cancellationToken);
    }

    private async Task<Guid> ResolveAsync(
        InstrumentClaimSet set,
        SourceProfile source,
        CancellationToken cancellationToken)
    {
        var known = await FindInstrumentAsync(set, cancellationToken);
        if (known is not null)
            return known.Value;

        var decision = await identity.ResolveAsync(ToRequest(set), source, cancellationToken);
        if (decision is IdentityDecision.Resolved resolved)
            return resolved.InstrumentId;

        throw new InvalidOperationException($"O lote não resolveu instrumento para {set.Kind}.");
    }

    private async Task<Guid?> FindInstrumentAsync(InstrumentClaimSet set, CancellationToken cancellationToken)
    {
        if (set.Identifiers.Count == 0)
            return null;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT instrument_id
            FROM instrument_aliases
            WHERE valid_to IS NULL
              AND (id_type, id_value) IN (SELECT * FROM unnest(@types, @values) AS key(id_type, id_value))
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter("types", set.Identifiers.Select(identifier => identifier.Type.ToString()).ToArray()));
        command.Parameters.Add(new NpgsqlParameter("values", set.Identifiers.Select(identifier => identifier.Value).ToArray()));

        var found = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            found.Add(reader.GetGuid(0));

        return found.Count switch
        {
            0 => null,
            1 => found[0],
            _ => throw new InvalidOperationException("Os identificadores do lote apontam para instrumentos diferentes."),
        };
    }

    private async Task<IReadOnlyList<string>> BatchesForAsync(Guid instrumentId, CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT correlation_id
            FROM outbox
            WHERE subject = @subject AND correlation_id IS NOT NULL
            ORDER BY correlation_id
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());

        var batchIds = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            batchIds.Add(reader.GetString(0));

        return batchIds;
    }

    private EventEnvelope<InstrumentCandidate> ToEnvelope(
        string batchId,
        InstrumentClaimSet set,
        SourceProfile source,
        Guid instrumentId,
        IReadOnlyList<CandidateClaim> claims) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.InstrumentCandidate,
            1,
            instrumentId.ToString(),
            time.GetUtcNow(),
            batchId,
            null,
            new InstrumentCandidate(
                instrumentId.ToString(),
                source.SourceSystem,
                set.ObservedAt,
                1,
                claims,
                set.Identifiers
                    .Select(identifier => new CandidateIdentifier(identifier.Type.ToString(), identifier.Value, source.SourceSystem))
                    .ToArray()));

    private static IdentityRequest ToRequest(InstrumentClaimSet set)
    {
        var identifiers = set.Identifiers
            .Select(identifier => new NormalizedIdentifier(identifier.Type, identifier.Value, null, identifier.Venue, null, null))
            .ToArray();

        return new IdentityRequest(
            set.Kind,
            Required(set, "name"),
            Required(set, "currency"),
            null,
            identifiers.FirstOrDefault(identifier => identifier.Type == IdentifierType.ISIN)?.Value,
            Text(set, "equity.shareClass"),
            null,
            Text(set, "segment"),
            identifiers);
    }

    private static SourceProfile SourceOf(string sourceId) =>
        sourceId.Equals(SourceProfile.Inoa.SourceSystem, StringComparison.OrdinalIgnoreCase)
            ? SourceProfile.Inoa
            : new SourceProfile(sourceId, CanCreateInstruments: false, CanAddAliases: false);

    private static SourceProfile SourceOf(string sourceId, SourceProfileConfig profile)
    {
        if (!sourceId.Equals(profile.SourceId, StringComparison.OrdinalIgnoreCase))
            return new SourceProfile(sourceId, CanCreateInstruments: false, CanAddAliases: false);

        var canAddAliases = sourceId.Equals(SourceProfile.Inoa.SourceSystem, StringComparison.OrdinalIgnoreCase);
        return new SourceProfile(profile.SourceId, profile.CanCreateInstruments, canAddAliases);
    }

    private static string Required(InstrumentClaimSet set, string path) =>
        Text(set, path) ?? throw new InvalidOperationException($"Claim {path} ausente no payload.");

    private static string? Text(InstrumentClaimSet set, string path)
    {
        var claim = set.Claims.FirstOrDefault(item => item.Path == path);
        return claim?.Value.ValueKind == JsonValueKind.String ? claim.Value.GetString() : null;
    }
}

public sealed record ReprojectResult(int Applied, IReadOnlyList<Guid> InstrumentIds);
