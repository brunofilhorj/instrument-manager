using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Registry.Client;
using InstrumentManager.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Persiste os claims do candidato, resolve cada campo e grava o outbox e a projeção de leitura na mesma transação.
/// Cada versão publicada leva junto o <see cref="InstrumentState"/> do instrumento, lido da projeção já refeita.
/// A política de campo vem do Registry e é lida uma vez por candidate: uma troca no meio não mistura versões.
/// O recálculo por mudança de política passa pelo mesmo caminho, sem claim novo e com a política do recálculo.
/// </summary>
public sealed class CandidateApplier(
    NpgsqlDataSource dataSource,
    ISurvivorshipEngine engine,
    IRegistryConfig<FieldPolicySet> policies,
    InstrumentReadProjector readModel,
    InstrumentStateReader stateReader,
    TimeProvider time)
{
    private const string IssueDatePath = "fixedIncome.issueDate";
    private const string StatusPath = "status";
    private const string TickerPath = "identifiers.TICKER";
    private static readonly ShadowComparer ShadowComparer = new();

    public async Task<CandidateApplyResult> ApplyAsync(
        EventEnvelope<InstrumentCandidate> envelope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var candidate = envelope.Data;
        if (string.IsNullOrWhiteSpace(candidate.InstrumentId))
            return new CandidateApplyResult(false, null);

        if (!Guid.TryParse(candidate.InstrumentId, out var instrumentId))
            throw new InvalidOperationException($"InstrumentId '{candidate.InstrumentId}' não é um UUID.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var policy = policies.Current;
        var instrument = await LockInstrumentAsync(connection, transaction, instrumentId, cancellationToken);
        var context = new ResolutionContext(connection, transaction, instrument, policy, OutboxCause.Of(envelope), time.GetUtcNow());
        var claimsWithModes = candidate.Claims
            .Select(claim => (Claim: claim, Mode: ParseMode(claim.Mode)))
            .ToArray();
        var hasNewActiveClaims = false;
        var insertedShadowPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (claim, mode) in claimsWithModes)
        {
            if (!await InsertClaimAsync(
                    connection,
                    transaction,
                    instrumentId,
                    envelope,
                    claim,
                    mode,
                    context.AsOf,
                    cancellationToken))
                continue;

            if (mode == SourceMode.Active)
                hasNewActiveClaims = true;
            else
                insertedShadowPaths.Add(claim.Path);
        }

        var activePaths = PathsToResolve(
            policy,
            instrument.Kind,
            claimsWithModes
                .Where(item => item.Mode == SourceMode.Active)
                .Select(item => item.Claim.Path));
        return await ResolveAndPublishAsync(
            context,
            activePaths,
            hasNewActiveClaims,
            insertedShadowPaths.ToArray(),
            candidate.SourceId,
            cancellationToken);
    }

    /// <summary>
    /// Recalcula, a partir dos claims já gravados, os caminhos do alvo com a política informada (decisão 14 do
    /// design da Fase 1). Nenhum claim novo: só campo com resultado diferente grava <see cref="ResolvedField"/> e evento.
    /// </summary>
    public async Task<CandidateApplyResult> RecalculateAsync(
        Guid instrumentId,
        FieldPolicyRecalculation recalculation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recalculation);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var instrument = await LockInstrumentAsync(connection, transaction, instrumentId, cancellationToken);
        var target = recalculation.TargetFor(instrument.Kind)
            ?? throw new InvalidOperationException($"Instrumento {instrumentId} ({instrument.Kind}) fora do recálculo.");
        var context = new ResolutionContext(
            connection, transaction, instrument, recalculation.Policy, recalculation.Cause, time.GetUtcNow());
        var targetPaths = target.AllPaths
            ? await ClaimedPathsAsync(connection, transaction, instrumentId, cancellationToken)
            : target.Paths;

        var paths = PathsToResolve(recalculation.Policy, instrument.Kind, targetPaths);
        return await ResolveAndPublishAsync(
            context,
            paths,
            hasNewActiveClaims: false,
            shadowPaths: [],
            shadowSourceId: string.Empty,
            cancellationToken);
    }

    /// <summary>
    /// Aplica <c>dq.resolved</c> de campo: grava o claim da curadoria com o valor e a validade e roda a survivorship.
    /// Instrumento Pending que deixa de ter conflito crítico é publicado. Categoria que não é Field não mexe no cadastro.
    /// </summary>
    public async Task<CandidateApplyResult> ApplyResolvedAsync(
        EventEnvelope<DqResolved> envelope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var resolved = envelope.Data;
        ArgumentNullException.ThrowIfNull(resolved);
        var eventId = Required(envelope.EventId, nameof(envelope.EventId));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await TryBeginResolvedAsync(connection, transaction, eventId, time.GetUtcNow(), cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return new CandidateApplyResult(false, null);
        }

        if (resolved.Category != DqCategory.Field || !IsValueDecision(resolved.Decision))
        {
            await transaction.CommitAsync(cancellationToken);
            return new CandidateApplyResult(false, null);
        }

        if (!Guid.TryParse(resolved.InstrumentId, out var instrumentId))
            throw new InvalidOperationException($"InstrumentId '{resolved.InstrumentId}' não é um UUID.");

        var path = Required(resolved.Path, nameof(resolved.Path));
        var instrument = await LockInstrumentAsync(connection, transaction, instrumentId, cancellationToken);
        var value = await CuratedValueAsync(connection, transaction, instrumentId, path, resolved, cancellationToken);
        var asOf = time.GetUtcNow();
        var inserted = await InsertCuratorshipClaimAsync(
            connection, transaction, instrumentId, path, value, resolved.ValidTo, asOf, cancellationToken);
        var policy = policies.Current;
        var context = new ResolutionContext(
            connection, transaction, instrument, policy, OutboxCause.ForResolution(envelope), asOf);
        var paths = PathsToResolve(policy, instrument.Kind, [path]);
        return await ResolveAndPublishAsync(
            context,
            paths,
            inserted,
            shadowPaths: [],
            shadowSourceId: string.Empty,
            cancellationToken);
    }

    /// <summary>
    /// Recalcula os instrumentos com claim da curadoria já vencido. Devolve quantos mudaram de valor ou de hold.
    /// </summary>
    public async Task<int> ExpireCuratorshipAsync(CancellationToken cancellationToken)
    {
        var asOf = time.GetUtcNow();
        var due = await ExpiredInstrumentsAsync(asOf, cancellationToken);
        var changed = 0;
        foreach (var instrumentId in due)
        {
            if (await RecomputeExpiredAsync(instrumentId, asOf, cancellationToken))
                changed++;
        }

        return changed;
    }

    /// <summary>
    /// Resolve Active paths and persists their read model; Shadow comparisons only add DQ outbox entries.
    /// All changes are committed atomically for the instrument.
    /// </summary>
    private async Task<CandidateApplyResult> ResolveAndPublishAsync(
        ResolutionContext context,
        IReadOnlyList<string> paths,
        bool hasNewActiveClaims,
        IReadOnlyList<string> shadowPaths,
        string shadowSourceId,
        CancellationToken cancellationToken,
        bool recompute = false)
    {
        var (connection, transaction, instrument, _, cause, asOf) = context;
        var instrumentId = instrument.InstrumentId;
        var allPaths = paths.Concat(shadowPaths).Distinct(StringComparer.Ordinal).ToArray();
        var claims = await LoadClaimsAsync(connection, transaction, instrumentId, allPaths, cancellationToken);
        var shadowMetrics = await CompareShadowAsync(
            context,
            shadowPaths,
            shadowSourceId,
            claims,
            cancellationToken);
        var activeClaims = claims.ToDictionary(
            entry => entry.Key,
            entry => entry.Value.Where(claim => claim.Mode == SourceMode.Active).ToList(),
            StringComparer.Ordinal);
        var resolution = paths.Count == 0
            ? FieldResolution.Empty
            : await ResolveFieldsAsync(context, activeClaims, cancellationToken);

        var quiet = paths.Count == 0 || (!hasNewActiveClaims && resolution.Changes.Count == 0);
        if (quiet && !await OutcomeChangedAsync(
                connection, transaction, instrumentId, resolution, recompute, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            shadowMetrics.Record();
            return new CandidateApplyResult(false, null);
        }

        var decisions = resolution.Decisions;
        var pending = decisions.Any(decision => decision.Result.Outcome == ResolutionOutcome.Pending);
        var published = await HasCreatedAsync(connection, transaction, instrumentId, cancellationToken);
        if (pending && !published)
        {
            await SetStatusAsync(connection, transaction, instrumentId, nameof(InstrumentStatus.Pending), cancellationToken);
            await EnqueueConflictsAsync(connection, transaction, cause, instrument, decisions, claims, context.Policy, asOf, cancellationToken);
            await ProjectReadModelAsync(connection, transaction, instrumentId, decisions, asOf, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            shadowMetrics.Record();
            return new CandidateApplyResult(false, null);
        }

        if (!pending && instrument.Status == nameof(InstrumentStatus.Pending))
        {
            var restored = await RegisteredStatusAsync(connection, transaction, instrumentId, cancellationToken)
                ?? nameof(InstrumentStatus.Active);
            await SetStatusAsync(connection, transaction, instrumentId, restored, cancellationToken);
            instrument = instrument with { Status = restored };
        }

        string? eventType = null;
        if (resolution.Changes.Count > 0)
        {
            eventType = await PublishAsync(
                connection,
                transaction,
                cause,
                instrument,
                resolution.Changes,
                asOf,
                resolution.StatusFrom,
                cancellationToken);
        }

        await EnqueueConflictsAsync(connection, transaction, cause, instrument, decisions, claims, context.Policy, asOf, cancellationToken);
        await ProjectReadModelAsync(connection, transaction, instrumentId, decisions, asOf, cancellationToken);
        if (eventType is not null)
            await EnqueueStateAsync(connection, transaction, cause, instrumentId, asOf, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        shadowMetrics.Record();
        return new CandidateApplyResult(eventType is not null, eventType);
    }

    private async Task<ShadowMetricsResult> CompareShadowAsync(
        ResolutionContext context,
        IReadOnlyList<string> shadowPaths,
        string shadowSourceId,
        IReadOnlyDictionary<string, List<ClaimRecord>> claims,
        CancellationToken cancellationToken)
    {
        if (shadowPaths.Count == 0)
            return ShadowMetricsResult.Empty;

        var (connection, transaction, instrument, policy, cause, asOf) = context;
        var expectedPaths = await ActiveClaimedPathsAsync(
            connection,
            transaction,
            instrument.InstrumentId,
            cancellationToken);
        var coverage = expectedPaths
            .Select(path => new ShadowCoverage(shadowSourceId, path, shadowPaths.Contains(path, StringComparer.Ordinal)))
            .Concat(shadowPaths
                .Except(expectedPaths, StringComparer.Ordinal)
                .Select(path => new ShadowCoverage(shadowSourceId, path, IsCovered: true)))
            .ToArray();

        var current = await LoadOpenAsync(connection, transaction, instrument.InstrumentId, shadowPaths, cancellationToken);
        var issuedOn = await LoadIssueDateAsync(connection, transaction, instrument.InstrumentId, cancellationToken);
        var divergences = 0;
        foreach (var path in shadowPaths)
        {
            if (!claims.TryGetValue(path, out var pathClaims))
                continue;

            var activeClaims = pathClaims.Where(claim => claim.Mode == SourceMode.Active).ToArray();
            var shadowClaims = pathClaims.Where(claim => claim.Mode == SourceMode.Shadow).ToArray();
            if (activeClaims.Length == 0 || shadowClaims.Length == 0)
                continue;

            var currentField = current.GetValueOrDefault(path)?.Field;
            var input = new ResolveInput(
                instrument.InstrumentId,
                path,
                pathClaims,
                currentField,
                policy.PolicyFor(instrument.Kind, path),
                asOf,
                IssuedOn: issuedOn);
            var activeResult = engine.Resolve(input with { Claims = activeClaims });
            var includingShadow = engine.Resolve(input);
            var divergence = ShadowComparer.Compare(
                activeResult,
                includingShadow,
                activeClaims,
                shadowClaims,
                currentField,
                shadowSourceId);
            if (divergence is null)
                continue;

            await InsertShadowDivergenceAsync(
                connection,
                transaction,
                instrument.InstrumentId,
                path,
                divergence,
                asOf,
                cancellationToken);
            await EnqueueAsync(
                connection,
                transaction,
                cause,
                EventTypes.DqShadowDivergenceDetected,
                instrument.InstrumentId.ToString(),
                asOf,
                new DqShadowDivergenceDetected(
                    instrument.InstrumentId.ToString(),
                    path,
                    divergence.SourceId,
                    divergence.ActiveValue,
                    divergence.ShadowValue,
                    divergence.Outcome.ToString()),
                cancellationToken);
            divergences++;
        }

        return new ShadowMetricsResult(shadowSourceId, coverage, divergences);
    }

    private static async Task<IReadOnlyList<string>> ActiveClaimedPathsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT path
            FROM claim
            WHERE instrument_id = @instrument_id AND mode = 'Active' AND revoked = false
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        var paths = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            paths.Add(reader.GetString(0));

        return paths;
    }

    private static async Task InsertShadowDivergenceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        string path,
        ShadowDivergence divergence,
        DateTimeOffset detectedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO shadow_divergence (
                divergence_id, instrument_id, path, active_value, shadow_value,
                source_id, detected_at)
            VALUES (
                @divergence_id, @instrument_id, @path, @active_value, @shadow_value,
                @source_id, @detected_at)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("divergence_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("path", path);
        command.Parameters.Add(Json("active_value", divergence.ActiveValue));
        command.Parameters.Add(Json("shadow_value", divergence.ShadowValue));
        command.Parameters.AddWithValue("source_id", divergence.SourceId);
        command.Parameters.AddWithValue("detected_at", detectedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static SourceMode ParseMode(string mode)
    {
        if (!Enum.TryParse<SourceMode>(mode, ignoreCase: false, out var parsed)
            || parsed is not (SourceMode.Active or SourceMode.Shadow))
            throw new InvalidOperationException($"Claim mode '{mode}' is invalid for the Master.");

        return parsed;
    }

    /// <summary>Roda a survivorship por grupo e grava cada campo cujo valor mudou, fechando o anterior.</summary>
    private async Task<FieldResolution> ResolveFieldsAsync(
        ResolutionContext context,
        IReadOnlyDictionary<string, List<ClaimRecord>> claims,
        CancellationToken cancellationToken)
    {
        var (connection, transaction, instrument, policy, _, asOf) = context;
        var instrumentId = instrument.InstrumentId;
        var paths = claims.Keys.ToArray();
        var current = await LoadOpenAsync(connection, transaction, instrumentId, paths, cancellationToken);
        var issuedOn = await LoadIssueDateAsync(connection, transaction, instrumentId, cancellationToken);
        var changes = new List<FieldChange>();
        var decisions = new List<FieldDecision>();
        DateOnly? statusFrom = null;

        foreach (var batch in Groups(policy, instrument.Kind, paths))
        {
            var inputs = batch
                .Select(path => new ResolveInput(
                    instrumentId,
                    path,
                    claims[path],
                    current.GetValueOrDefault(path)?.Field,
                    policy.PolicyFor(instrument.Kind, path),
                    asOf,
                    false,
                    issuedOn))
                .ToArray();

            var resolved = inputs.Length > 1 ? engine.ResolveGroup(inputs) : [engine.Resolve(inputs[0])];
            for (var i = 0; i < inputs.Length; i++)
            {
                decisions.Add(new FieldDecision(inputs[i].Path, resolved[i]));
                var next = resolved[i].Next;
                if (next is null)
                    continue;

                var previous = current.GetValueOrDefault(inputs[i].Path);
                if (previous is not null)
                    await CloseAsync(connection, transaction, previous, next.ValidFrom, cancellationToken);

                await InsertResolvedAsync(connection, transaction, next, cancellationToken);
                var winner = claims[inputs[i].Path].First(claim => claim.ClaimId == next.WinningClaimId);
                changes.Add(new FieldChange(
                    inputs[i].Path,
                    previous?.Field.Value,
                    next.Value,
                    resolved[i].Outcome,
                    winner.SourceId));
                current[inputs[i].Path] = new OpenField(next);
                if (inputs[i].Path == StatusPath)
                    statusFrom = next.ValidFrom;
            }
        }

        return new FieldResolution(decisions, changes, statusFrom);
    }

    private async Task ProjectReadModelAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        IReadOnlyList<FieldDecision> decisions,
        DateTimeOffset projectedAt,
        CancellationToken cancellationToken)
    {
        var version = await PublishedVersionAsync(connection, transaction, instrumentId, cancellationToken);
        var outcomes = decisions.ToDictionary(
            decision => decision.Path,
            decision => decision.Result.Outcome,
            StringComparer.Ordinal);
        await readModel.ProjectAsync(
            connection,
            transaction,
            new ReadModelUpdate(instrumentId, version, outcomes, projectedAt),
            cancellationToken);
    }

    private async Task EnqueueStateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        OutboxCause cause,
        Guid instrumentId,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        var state = await stateReader.LoadAsync(connection, transaction, instrumentId, cancellationToken)
            ?? throw new InvalidOperationException($"Instrumento {instrumentId} publicado sem projeção de leitura.");
        await EnqueueAsync(
            connection,
            transaction,
            cause,
            EventTypes.InstrumentState,
            state.InstrumentId,
            asOf,
            state,
            cancellationToken);
    }

    private static IReadOnlyList<string> PathsToResolve(
        FieldPolicySet policy,
        InstrumentKind kind,
        IEnumerable<string> incoming)
    {
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var incomingPath in incoming)
        {
            if (string.IsNullOrWhiteSpace(incomingPath))
                continue;

            foreach (var path in policy.GroupOf(kind, incomingPath))
                paths.Add(path);
        }

        return paths.ToArray();
    }

    private static async Task<IReadOnlyList<string>> ClaimedPathsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT DISTINCT path FROM claim WHERE instrument_id = @instrument_id",
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        var paths = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            paths.Add(reader.GetString(0));

        return paths;
    }

    private static IEnumerable<IReadOnlyList<string>> Groups(
        FieldPolicySet policy,
        InstrumentKind kind,
        IEnumerable<string> paths)
    {
        var pending = paths.ToHashSet(StringComparer.Ordinal);
        while (pending.Count > 0)
        {
            var path = pending.First();
            var members = policy.GroupOf(kind, path)
                .Where(pending.Contains)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (members.Length == 0)
                members = [path];

            foreach (var member in members)
                pending.Remove(member);

            yield return members;
        }
    }

    private async Task<InstrumentRow> LockInstrumentAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT kind, status, name
            FROM instrument
            WHERE instrument_id = @instrument_id
            FOR UPDATE
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException($"Instrumento {instrumentId} não existe.");

        return new InstrumentRow(
            instrumentId,
            Enum.Parse<InstrumentKind>(reader.GetString(0)),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private async Task<bool> RecomputeExpiredAsync(
        Guid instrumentId,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        var heldBefore = await HeldPathsAsync(instrumentId, cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var instrument = await LockInstrumentAsync(connection, transaction, instrumentId, cancellationToken);
        var expired = await ExpiredPathsAsync(connection, transaction, instrumentId, asOf, cancellationToken);
        if (expired.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return false;
        }

        var policy = policies.Current;
        var context = new ResolutionContext(
            connection, transaction, instrument, policy, OutboxCause.ForExpiry(instrumentId, asOf), asOf);
        var paths = PathsToResolve(policy, instrument.Kind, expired);
        var result = await ResolveAndPublishAsync(
            context,
            paths,
            hasNewActiveClaims: false,
            shadowPaths: [],
            shadowSourceId: string.Empty,
            cancellationToken,
            recompute: true);
        var heldAfter = await HeldPathsAsync(instrumentId, cancellationToken);
        return result.Published || !heldBefore.SetEquals(heldAfter);
    }

    private async Task<HashSet<string>> HeldPathsAsync(Guid instrumentId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT held_paths FROM instrument_read WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        var held = await command.ExecuteScalarAsync(cancellationToken) as string[] ?? [];
        return held.ToHashSet(StringComparer.Ordinal);
    }

    private async Task<IReadOnlyList<Guid>> ExpiredInstrumentsAsync(
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT instrument_id
            FROM claim
            WHERE source_id = @source
              AND mode = 'Active'
              AND revoked = false
              AND valid_to IS NOT NULL
              AND valid_to < @day
            ORDER BY instrument_id
            """,
            connection);
        command.Parameters.AddWithValue("source", KnownSources.Curatorship);
        command.Parameters.Add(Date("day", AsOfDate(asOf)));
        var instruments = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            instruments.Add(reader.GetGuid(0));

        return instruments;
    }

    private static async Task<IReadOnlyList<string>> ExpiredPathsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT path
            FROM claim
            WHERE instrument_id = @instrument_id
              AND source_id = @source
              AND mode = 'Active'
              AND revoked = false
              AND valid_to IS NOT NULL
              AND valid_to < @day
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("source", KnownSources.Curatorship);
        command.Parameters.Add(Date("day", AsOfDate(asOf)));
        var paths = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            paths.Add(reader.GetString(0));

        return paths;
    }

    private static async Task<bool> TryBeginResolvedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string eventId,
        DateTimeOffset appliedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO applied_dq_resolved (event_id, applied_at)
            VALUES (@event_id, @applied_at)
            ON CONFLICT (event_id) DO NOTHING
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.AddWithValue("applied_at", appliedAt);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static async Task<JsonElement> CuratedValueAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        string path,
        DqResolved resolved,
        CancellationToken cancellationToken)
    {
        var claimId = resolved.WinningClaimId?.Trim();
        if (!string.IsNullOrEmpty(claimId))
        {
            if (!Guid.TryParse(claimId, out var id))
                throw new InvalidOperationException($"WinningClaimId '{claimId}' não é um UUID.");

            await using var command = new NpgsqlCommand(
                """
                SELECT value::text
                FROM claim
                WHERE claim_id = @claim_id AND instrument_id = @instrument_id AND path = @path
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("claim_id", id);
            command.Parameters.AddWithValue("instrument_id", instrumentId);
            command.Parameters.AddWithValue("path", path);
            if (await command.ExecuteScalarAsync(cancellationToken) is not string json)
                throw new InvalidOperationException($"Claim '{claimId}' não está no instrumento.");

            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }

        if (resolved.Value is { } value && value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            return value.Clone();

        throw new InvalidOperationException("dq.resolved de campo precisa do claim vencedor ou do valor informado.");
    }

    private static async Task<bool> InsertCuratorshipClaimAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        string path,
        JsonElement value,
        DateOnly? validTo,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        await using var existing = new NpgsqlCommand(
            """
            SELECT claim_id
            FROM claim
            WHERE instrument_id = @instrument_id
              AND path = @path
              AND source_id = @source_id
              AND observed_at = @observed_at
              AND value = @value
              AND valid_to IS NOT DISTINCT FROM @valid_to
              AND mode = 'Active'
            """,
            connection,
            transaction);
        existing.Parameters.AddWithValue("instrument_id", instrumentId);
        existing.Parameters.AddWithValue("path", path);
        existing.Parameters.AddWithValue("source_id", KnownSources.Curatorship);
        existing.Parameters.AddWithValue("observed_at", asOf);
        existing.Parameters.Add(Json("value", value));
        existing.Parameters.Add(Date("valid_to", validTo));
        if (await existing.ExecuteScalarAsync(cancellationToken) is Guid)
            return false;

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO claim (
                claim_id, instrument_id, path, value, source_id,
                observed_at, recorded_at, confidence, valid_from, valid_to, batch_id, mode)
            VALUES (
                @claim_id, @instrument_id, @path, @value, @source_id,
                @observed_at, @recorded_at, @confidence, NULL, @valid_to, NULL, 'Active')
            """,
            connection,
            transaction);
        insert.Parameters.AddWithValue("claim_id", Guid.CreateVersion7());
        insert.Parameters.AddWithValue("instrument_id", instrumentId);
        insert.Parameters.AddWithValue("path", path);
        insert.Parameters.Add(Json("value", value));
        insert.Parameters.AddWithValue("source_id", KnownSources.Curatorship);
        insert.Parameters.AddWithValue("observed_at", asOf);
        insert.Parameters.AddWithValue("recorded_at", asOf);
        insert.Parameters.AddWithValue("confidence", 1d);
        insert.Parameters.Add(Date("valid_to", validTo));
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return true;
    }

    private static async Task<bool> OutcomeChangedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        FieldResolution resolution,
        bool recompute,
        CancellationToken cancellationToken)
    {
        if (!recompute)
            return false;

        await using var command = new NpgsqlCommand(
            "SELECT held_paths FROM instrument_read WHERE instrument_id = @instrument_id",
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        var previous = await command.ExecuteScalarAsync(cancellationToken) as string[] ?? [];
        var outcomes = resolution.Decisions.ToDictionary(
            decision => decision.Path,
            decision => decision.Result.Outcome,
            StringComparer.Ordinal);
        return !new HashSet<string>(previous, StringComparer.Ordinal)
            .SetEquals(HeldFields.Next(previous, outcomes));
    }

    private static async Task<string?> RegisteredStatusAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT value::text
            FROM resolved_field
            WHERE instrument_id = @instrument_id AND path = @path AND valid_to IS NULL
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("path", StatusPath);
        if (await command.ExecuteScalarAsync(cancellationToken) is not string json)
            return null;

        using var document = JsonDocument.Parse(json);
        var value = document.RootElement;
        if (value.ValueKind != JsonValueKind.String)
            return null;
        if (!Enum.TryParse<InstrumentStatus>(value.GetString(), out var status) || status == InstrumentStatus.Pending)
            return null;

        return status.ToString();
    }

    private static bool IsValueDecision(string? decision) =>
        decision is "ChooseClaim" or "InformValue";

    private static string Required(string? value, string name)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new InvalidOperationException($"'{name}' é obrigatório no dq.resolved.");

        return trimmed;
    }

    private static DateOnly AsOfDate(DateTimeOffset asOf) => DateOnly.FromDateTime(asOf.DateTime);

    private async Task<bool> InsertClaimAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        EventEnvelope<InstrumentCandidate> envelope,
        CandidateClaim claim,
        SourceMode mode,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(claim.Path))
            return false;

        var candidate = envelope.Data;

        var validFrom = claim.ValidFrom is null
            ? (DateOnly?)null
            : DateOnly.FromDateTime(claim.ValidFrom.Value.DateTime);

        await using var existing = new NpgsqlCommand(
            """
            SELECT claim_id
            FROM claim
            WHERE instrument_id = @instrument_id
              AND path = @path
              AND source_id = @source_id
              AND observed_at = @observed_at
              AND value = @value
              AND valid_from IS NOT DISTINCT FROM @valid_from
              AND mode = @mode
            """,
            connection,
            transaction);
        existing.Parameters.AddWithValue("instrument_id", instrumentId);
        existing.Parameters.AddWithValue("path", claim.Path);
        existing.Parameters.AddWithValue("source_id", candidate.SourceId);
        existing.Parameters.AddWithValue("observed_at", candidate.ObservedAt);
        existing.Parameters.Add(Json("value", claim.Value));
        existing.Parameters.Add(Date("valid_from", validFrom));
        existing.Parameters.AddWithValue("mode", mode.ToString());
        var found = await existing.ExecuteScalarAsync(cancellationToken);
        if (found is Guid)
            return false;

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO claim (
                claim_id, instrument_id, path, value, source_id,
                observed_at, recorded_at, confidence, valid_from, batch_id, mode)
            VALUES (
                @claim_id, @instrument_id, @path, @value, @source_id,
                @observed_at, @recorded_at, @confidence, @valid_from, @batch_id, @mode)
            """,
            connection,
            transaction);
        insert.Parameters.AddWithValue("claim_id", Guid.CreateVersion7());
        insert.Parameters.AddWithValue("instrument_id", instrumentId);
        insert.Parameters.AddWithValue("path", claim.Path);
        insert.Parameters.Add(Json("value", claim.Value));
        insert.Parameters.AddWithValue("source_id", candidate.SourceId);
        insert.Parameters.AddWithValue("observed_at", candidate.ObservedAt);
        insert.Parameters.AddWithValue("recorded_at", recordedAt);
        // Confiança omitida não é rejeição. A semente usa mínimo 0 e a fonte pode não enviar o score.
        insert.Parameters.AddWithValue("confidence", claim.Confidence ?? 1d);
        insert.Parameters.Add(Date("valid_from", validFrom));
        insert.Parameters.AddWithValue("mode", mode.ToString());
        // O CorrelationId do candidate é o lote do Landing. Um replay que traz o mesmo claim
        // não grava linha nova, então o claim fica com o lote que o trouxe primeiro.
        insert.Parameters.Add(Text("batch_id", envelope.CorrelationId));
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Lê os claims dos caminhos. A troca de ticker aprovada na curadoria de identidade vale também para o campo: o claim
    /// com outro ticker, anterior à decisão, volta como revogado. A linha gravada não muda, e o ticker diferente que
    /// chegar depois da decisão continua divergindo.
    /// </summary>
    private static async Task<Dictionary<string, List<ClaimRecord>>> LoadClaimsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        var claims = new Dictionary<string, List<ClaimRecord>>(StringComparer.Ordinal);
        if (paths.Count == 0)
            return claims;

        await using var command = new NpgsqlCommand(
            """
            WITH accepted AS MATERIALIZED (
                SELECT identifier->'Value' AS ticker, resolved_at
                FROM quarantine
                CROSS JOIN LATERAL jsonb_array_elements(identifiers) AS identifier
                WHERE target_instrument_id = @instrument_id
                  AND decision = @assign
                  AND identifier->>'Type' = @ticker_type
            )
            SELECT claim_id, path, value::text, source_id, observed_at, recorded_at,
                   confidence, valid_from, valid_to,
                   revoked OR (path = @ticker_path AND EXISTS (
                       SELECT 1
                       FROM accepted
                       WHERE accepted.resolved_at >= claim.recorded_at AND accepted.ticker <> claim.value)),
                   upstream_origin, mode
            FROM claim
            WHERE instrument_id = @instrument_id AND path = ANY(@paths)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("assign", DqResolved.AssignInstrument);
        command.Parameters.AddWithValue("ticker_type", nameof(IdentifierType.TICKER));
        command.Parameters.AddWithValue("ticker_path", TickerPath);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.Add(new NpgsqlParameter("paths", paths.ToArray()));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var path = reader.GetString(1);
            if (!claims.TryGetValue(path, out var list))
            {
                list = [];
                claims[path] = list;
            }

            using var document = JsonDocument.Parse(reader.GetString(2));
            list.Add(new ClaimRecord(
                reader.GetGuid(0),
                instrumentId,
                path,
                document.RootElement.Clone(),
                reader.GetString(3),
                reader.GetFieldValue<DateTimeOffset>(4),
                reader.GetFieldValue<DateTimeOffset>(5),
                reader.GetDouble(6),
                reader.IsDBNull(7) ? null : reader.GetFieldValue<DateOnly>(7),
                reader.IsDBNull(8) ? null : reader.GetFieldValue<DateOnly>(8),
                reader.GetBoolean(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                Enum.Parse<SourceMode>(reader.GetString(11), ignoreCase: false)));
        }

        return claims;
    }

    private static async Task<Dictionary<string, OpenField>> LoadOpenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        var open = new Dictionary<string, OpenField>(StringComparer.Ordinal);
        if (paths.Count == 0)
            return open;

        await using var command = new NpgsqlCommand(
            """
            SELECT path, value::text, winning_claim_id, valid_from, recorded_at
            FROM resolved_field
            WHERE instrument_id = @instrument_id
              AND valid_to IS NULL
              AND path = ANY(@paths)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.Add(new NpgsqlParameter("paths", paths.ToArray()));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            using var document = JsonDocument.Parse(reader.GetString(1));
            var field = new ResolvedField(
                instrumentId,
                reader.GetString(0),
                document.RootElement.Clone(),
                reader.GetGuid(2),
                reader.GetFieldValue<DateOnly>(3),
                null,
                reader.GetFieldValue<DateTimeOffset>(4));
            open[field.Path] = new OpenField(field);
        }

        return open;
    }

    private static async Task<DateOnly?> LoadIssueDateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT value::text
            FROM resolved_field
            WHERE instrument_id = @instrument_id AND path = @path AND valid_to IS NULL
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("path", IssueDatePath);
        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        if (scalar is not string json)
            return null;

        using var document = JsonDocument.Parse(json);
        var value = document.RootElement;
        if (value.ValueKind != JsonValueKind.String)
            return null;

        return DateOnly.TryParse(value.GetString(), out var date) ? date : null;
    }

    private static async Task CloseAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        OpenField previous,
        DateOnly nextFrom,
        CancellationToken cancellationToken)
    {
        var dayBefore = nextFrom.AddDays(-1);
        var validTo = dayBefore >= previous.Field.ValidFrom ? dayBefore : previous.Field.ValidFrom;
        await using var command = new NpgsqlCommand(
            """
            UPDATE resolved_field
            SET valid_to = @valid_to
            WHERE instrument_id = @instrument_id
              AND path = @path
              AND valid_from = @valid_from
              AND recorded_at = @recorded_at
              AND valid_to IS NULL
            """,
            connection,
            transaction);
        command.Parameters.Add(Date("valid_to", validTo));
        command.Parameters.AddWithValue("instrument_id", previous.Field.InstrumentId);
        command.Parameters.AddWithValue("path", previous.Field.Path);
        command.Parameters.Add(Date("valid_from", previous.Field.ValidFrom));
        command.Parameters.AddWithValue("recorded_at", previous.Field.RecordedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InsertResolvedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ResolvedField field,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO resolved_field (
                instrument_id, path, value, winning_claim_id, valid_from, valid_to, recorded_at)
            VALUES (
                @instrument_id, @path, @value, @winning_claim_id, @valid_from, NULL, @recorded_at)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", field.InstrumentId);
        command.Parameters.AddWithValue("path", field.Path);
        command.Parameters.Add(Json("value", field.Value));
        command.Parameters.AddWithValue("winning_claim_id", field.WinningClaimId);
        command.Parameters.Add(Date("valid_from", field.ValidFrom));
        command.Parameters.AddWithValue("recorded_at", field.RecordedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<string> PublishAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        OutboxCause cause,
        InstrumentRow instrument,
        IReadOnlyList<FieldChange> changes,
        DateTimeOffset asOf,
        DateOnly? statusFrom,
        CancellationToken cancellationToken)
    {
        var created = await HasCreatedAsync(connection, transaction, instrument.InstrumentId, cancellationToken);
        var version = await PublishedVersionAsync(connection, transaction, instrument.InstrumentId, cancellationToken) + 1;
        var subject = instrument.InstrumentId.ToString();
        var status = await ApplyStatusAsync(
            connection,
            transaction,
            cause,
            instrument,
            changes,
            asOf,
            statusFrom,
            cancellationToken);

        if (!created)
        {
            var fields = await LoadRegisterAsync(connection, transaction, instrument.InstrumentId, cancellationToken);
            await EnqueueAsync(
                connection,
                transaction,
                cause,
                EventTypes.InstrumentCreated,
                subject,
                asOf,
                new InstrumentCreated(subject, version, Register(instrument.Kind, status, fields)),
                cancellationToken);
            return EventTypes.InstrumentCreated;
        }

        await EnqueueAsync(
            connection,
            transaction,
            cause,
            EventTypes.InstrumentUpdated,
            subject,
            asOf,
            new InstrumentUpdated(subject, version, asOf, changes),
            cancellationToken);
        return EventTypes.InstrumentUpdated;
    }

    private static async Task<string> ApplyStatusAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        OutboxCause cause,
        InstrumentRow instrument,
        IReadOnlyList<FieldChange> changes,
        DateTimeOffset asOf,
        DateOnly? statusFrom,
        CancellationToken cancellationToken)
    {
        var statusChange = changes.FirstOrDefault(change => change.Path == StatusPath);
        if (statusChange?.New is not JsonElement next
            || next.ValueKind != JsonValueKind.String
            || !Enum.TryParse<InstrumentStatus>(next.GetString(), out var parsed)
            || string.Equals(parsed.ToString(), instrument.Status, StringComparison.Ordinal))
            return instrument.Status;

        await using var update = new NpgsqlCommand(
            """
            UPDATE instrument
            SET status = @status
            WHERE instrument_id = @instrument_id
            """,
            connection,
            transaction);
        update.Parameters.AddWithValue("status", parsed.ToString());
        update.Parameters.AddWithValue("instrument_id", instrument.InstrumentId);
        await update.ExecuteNonQueryAsync(cancellationToken);

        await EnqueueAsync(
            connection,
            transaction,
            cause,
            EventTypes.InstrumentStatusChanged,
            instrument.InstrumentId.ToString(),
            asOf,
            new InstrumentStatusChanged(
                instrument.InstrumentId.ToString(),
                instrument.Status,
                parsed.ToString(),
                statusFrom ?? DateOnly.FromDateTime(asOf.DateTime)),
            cancellationToken);
        return parsed.ToString();
    }

    private static async Task<bool> HasCreatedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM outbox
                WHERE subject = @subject AND type = @type)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue("type", EventTypes.InstrumentCreated);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private static async Task<long> PublishedVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT COUNT(*)
            FROM outbox
            WHERE subject = @subject AND type = ANY(@types)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.Add(new NpgsqlParameter(
            "types",
            new[] { EventTypes.InstrumentCreated, EventTypes.InstrumentUpdated }));
        var count = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(count);
    }

    private static async Task<IReadOnlyList<RegisterField>> LoadRegisterAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        var fields = new List<RegisterField>();
        await using var command = new NpgsqlCommand(
            """
            SELECT path, value::text
            FROM resolved_field
            WHERE instrument_id = @instrument_id AND valid_to IS NULL
            ORDER BY path
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            using var document = JsonDocument.Parse(reader.GetString(1));
            fields.Add(new RegisterField(reader.GetString(0), document.RootElement.Clone()));
        }

        return fields;
    }

    private static async Task SetStatusAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        string status,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE instrument
            SET status = @status
            WHERE instrument_id = @instrument_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnqueueConflictsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        OutboxCause cause,
        InstrumentRow instrument,
        IReadOnlyList<FieldDecision> decisions,
        IReadOnlyDictionary<string, List<ClaimRecord>> claims,
        FieldPolicySet policy,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        var byId = new Dictionary<Guid, ClaimRecord>();
        foreach (var claim in claims.Values.SelectMany(path => path))
            byId[claim.ClaimId] = claim;

        var instrumentId = instrument.InstrumentId.ToString();
        foreach (var decision in decisions)
        {
            // Retido só por causa do grupo: a dúvida é do outro campo, que emite o próprio conflito.
            if (decision.Result.Conflict is null or { IsGroupHold: true })
                continue;
            if (decision.Result.Outcome is not (ResolutionOutcome.Held or ResolutionOutcome.Pending))
                continue;

            var disputed = new List<DisputedClaim>();
            foreach (var claimId in decision.Result.Conflict.DisputedClaimIds)
            {
                if (!byId.TryGetValue(claimId, out var claim))
                    continue;

                disputed.Add(new DisputedClaim(claimId.ToString(), claim.SourceId, claim.Value));
            }

            await EnqueueAsync(
                connection,
                transaction,
                cause,
                EventTypes.DqConflictDetected,
                instrumentId,
                asOf,
                new DqConflictDetected(
                    instrumentId,
                    decision.Path,
                    disputed,
                    decision.Result.Conflict.Reason,
                    DqCategory.Field,
                    CriticalityOf(policy, instrument.Kind, decision.Path),
                    instrument.Kind.ToString(),
                    instrument.Name),
                cancellationToken);
        }
    }

    private static Criticality? CriticalityOf(FieldPolicySet policy, InstrumentKind kind, string path) =>
        policy.Covers(kind) ? policy.PolicyFor(kind, path).Criticality : null;

    private static async Task EnqueueAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        OutboxCause cause,
        string type,
        string subject,
        DateTimeOffset occurredAt,
        T data,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO outbox (
                event_id, type, schema_version, subject, occurred_at,
                correlation_id, causation_id, payload, trace_parent)
            VALUES (
                @event_id, @type, @schema_version, @subject, @occurred_at,
                @correlation_id, @causation_id, @payload, @trace_parent)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("event_id", Guid.CreateVersion7().ToString());
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("schema_version", SchemaFiles.LatestOf(type).Version);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("occurred_at", occurredAt);
        command.Parameters.Add(new NpgsqlParameter("correlation_id", NpgsqlDbType.Text)
        {
            Value = (object?)cause.CorrelationId ?? DBNull.Value,
        });
        command.Parameters.AddWithValue("causation_id", cause.CausationId);
        command.Parameters.Add(Json("payload", JsonSerializer.SerializeToElement(data)));
        command.Parameters.Add(new NpgsqlParameter("trace_parent", NpgsqlDbType.Text)
        {
            Value = (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value,
        });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static JsonElement Register(InstrumentKind kind, string status, IReadOnlyList<RegisterField> fields)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", kind.ToString());
            writer.WriteString("status", status);
            writer.WriteStartObject("fields");
            foreach (var field in fields)
            {
                writer.WritePropertyName(field.Path);
                field.Value.WriteTo(writer);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        using var document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }

    private static NpgsqlParameter Json(string name, JsonElement value) =>
        new(name, NpgsqlDbType.Jsonb) { Value = value.GetRawText() };

    private static NpgsqlParameter Date(string name, DateOnly? value) =>
        new(name, NpgsqlDbType.Date) { Value = value is null ? DBNull.Value : value.Value };

    private static NpgsqlParameter Text(string name, string? value) =>
        new(name, NpgsqlDbType.Text) { Value = string.IsNullOrWhiteSpace(value) ? DBNull.Value : value };

    private sealed record FieldDecision(string Path, ResolutionResult Result);

    private sealed record FieldResolution(
        IReadOnlyList<FieldDecision> Decisions,
        IReadOnlyList<FieldChange> Changes,
        DateOnly? StatusFrom)
    {
        public static FieldResolution Empty { get; } = new([], [], null);
    }

    private sealed record ShadowCoverage(string SourceId, string Path, bool IsCovered);

    private sealed record ShadowMetricsResult(
        string SourceId,
        IReadOnlyList<ShadowCoverage> Coverage,
        long Divergences)
    {
        public static ShadowMetricsResult Empty { get; } = new(string.Empty, [], 0);

        public void Record()
        {
            foreach (var item in Coverage)
                MasterShadowMetrics.RecordCoverage(item.SourceId, item.Path, item.IsCovered);

            if (Divergences > 0)
                MasterShadowMetrics.RecordDivergences(SourceId, Divergences);
        }
    }

    /// <summary>O que toda a resolução de um instrumento compartilha: a transação, a política e a causa dos eventos.</summary>
    private sealed record ResolutionContext(
        NpgsqlConnection Connection,
        NpgsqlTransaction Transaction,
        InstrumentRow Instrument,
        FieldPolicySet Policy,
        OutboxCause Cause,
        DateTimeOffset AsOf);

    private sealed record InstrumentRow(Guid InstrumentId, InstrumentKind Kind, string Status, string? Name);

    private sealed record OpenField(ResolvedField Field);

    private sealed record RegisterField(string Path, JsonElement Value);
}
