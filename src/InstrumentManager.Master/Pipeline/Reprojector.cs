using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
using Npgsql;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Relê um lote do Landing, mapeia os claims que já estão no payload e reaplica a survivorship.
/// </summary>
public sealed class Reprojector(
    NpgsqlDataSource dataSource,
    IRawStorage storage,
    RawBatchStore batches,
    MapperRegistry mappers,
    IRegistryCollection<SourceProfile> profiles,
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

    public async Task<ReprojectResult> ReplaySourceAsync(
        string sourceId,
        DateOnly? since,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        await EnsureSchemaAsync(cancellationToken);
        var batchesForSource = await batches.FindBySourceAsync(sourceId, since, cancellationToken);
        var applied = 0;
        var instruments = new HashSet<Guid>();
        foreach (var batch in batchesForSource)
        {
            var result = await ReplayBatchAsync(batch.BatchId, null, cancellationToken);
            applied += result.Applied;
            foreach (var instrumentId in result.InstrumentIds)
                instruments.Add(instrumentId);
        }

        return new ReprojectResult(applied, instruments.ToArray());
    }

    /// <summary>Uses the current profile of the source: claims outside its Active and Shadow targets, or that need approval, are not applied.</summary>
    public async Task<ReprojectResult> ReplayBatchAsync(
        string batchId,
        Guid? onlyInstrumentId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(batchId))
            throw new ArgumentException("BatchId vazio.", nameof(batchId));

        await EnsureSchemaAsync(cancellationToken);
        var stored = await batches.FindAsync(batchId, cancellationToken)
            ?? throw new InvalidOperationException($"Lote {batchId} não está no Landing.");

        var payload = await storage.GetAsync(stored.ObjectUri, cancellationToken);
        var source = profiles.Find(stored.SourceId)?.Current
            ?? throw new InvalidOperationException($"No source profile is registered for '{stored.SourceId}'.");
        var applied = new List<Guid>();

        var ready = new List<(InstrumentClaimSet Set, Guid InstrumentId, IReadOnlyList<CandidateClaim> Claims)>();
        foreach (var set in Map(stored, payload))
        {
            var claims = ClaimsFor(set, source);
            if (claims.Count == 0)
                continue;

            if (await ResolveAsync(set, source, cancellationToken) is not { } instrumentId)
                continue;
            if (onlyInstrumentId is not null && instrumentId != onlyInstrumentId)
                continue;
            // Same rule as the first run: an older line only leaves its identifiers.
            if (set.Line is { } line && !await identity.TakeLineAsync(instrumentId, source, line, cancellationToken))
                continue;

            ready.Add((set, instrumentId, claims));
        }

        // The projection copies the aliases, so every line has to be resolved before.
        foreach (var (set, instrumentId, claims) in ready)
        {
            var candidate = ToEnvelope(stored.BatchId, set, source, instrumentId, claims);
            await applier.ApplyAsync(candidate, cancellationToken);
            applied.Add(instrumentId);
        }

        return new ReprojectResult(applied.Count, applied.Distinct().ToArray());
    }

    /// <summary>The batch date is the mapper's today, so date rules give the same result as in the first run.</summary>
    private IEnumerable<InstrumentClaimSet> Map(RawBatch batch, ReadOnlyMemory<byte> payload)
    {
        var raw = new RawEnvelope(
            batch.SourceId,
            batch.BatchId,
            batch.Format,
            payload,
            batch.RecordedAt,
            null,
            new Dictionary<string, string>());
        return mappers.Require(batch.Format)
            .Map(raw, DateOnly.FromDateTime(batch.RecordedAt.UtcDateTime))
            .ClaimSets()
            .OrderByDescending(set => set.Line, TradingLine.Recency);
    }

    private static IReadOnlyList<CandidateClaim> ClaimsFor(
        InstrumentClaimSet set,
        SourceProfile source)
    {
        var claims = new List<CandidateClaim>(set.Claims.Count);
        foreach (var claim in set.Claims)
        {
            var mode = ScopeDecider.Decide(source, set.Kind, claim.Path);
            // Active fields of these sources only become claims after approval, in the enrichment pipeline.
            if (mode is SourceMode.Off || source.ClaimsNeedEnrichment(mode))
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
        await OwnerSchema.RequireAsync(dataSource, cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await MasterSchema.ApplyAsync(connection, cancellationToken);
    }

    private async Task<Guid?> ResolveAsync(
        InstrumentClaimSet set,
        SourceProfile source,
        CancellationToken cancellationToken)
    {
        if (await FindInstrumentAsync(set, cancellationToken) is { } known)
        {
            // Found by the ticker or the ISIN, but the security id is new and has to be linked.
            return set.Line is null || await HasLineAsync(known, set.Line, cancellationToken)
                ? known
                : await ResolveLineAsync(set, source, cancellationToken);
        }

        var decision = await identity.ResolveAsync(ToRequest(set), source, cancellationToken);
        if (decision is IdentityDecision.Resolved resolved)
            return resolved.InstrumentId;

        throw new InvalidOperationException($"O lote não resolveu instrumento para {set.Kind}.");
    }

    /// <summary>
    /// Null for a line in conflict with a known instrument: it went to quarantine, as in the first run.
    /// </summary>
    private async Task<Guid?> ResolveLineAsync(
        InstrumentClaimSet set,
        SourceProfile source,
        CancellationToken cancellationToken) =>
        await identity.ResolveAsync(ToRequest(set), source, cancellationToken) switch
        {
            IdentityDecision.Resolved resolved => resolved.InstrumentId,
            _ => null,
        };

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

    private async Task<bool> HasLineAsync(Guid instrumentId, TradingLine line, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM instrument_aliases
                WHERE instrument_id = @instrument_id AND id_type = @id_type AND id_value = @id_value AND valid_to IS NULL)
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("id_type", nameof(IdentifierType.B3_SECURITY_ID));
        command.Parameters.AddWithValue("id_value", line.Id);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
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
                source.SourceId,
                set.ObservedAt,
                1,
                claims,
                set.Identifiers
                    .Select(identifier => new CandidateIdentifier(identifier.Type.ToString(), identifier.Value, source.SourceId))
                    .ToArray()));

    private static IdentityRequest ToRequest(InstrumentClaimSet set)
    {
        var identifiers = set.NormalizedIdentifiers();

        return new IdentityRequest(
            set.Kind,
            Required(set, "name"),
            Required(set, "currency"),
            null,
            identifiers.FirstOrDefault(identifier => identifier.Type == IdentifierType.ISIN)?.Value,
            Text(set, "equity.shareClass"),
            null,
            Text(set, "segment"),
            identifiers,
            Text(set, "marketClassification"));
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
