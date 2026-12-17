using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Registry.Client;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Persiste os claims do candidato, resolve cada campo e grava o outbox e a projeção de leitura na mesma transação.
/// Cada versão publicada leva junto o <see cref="InstrumentState"/> do instrumento, lido da projeção já refeita.
/// A política de campo vem do Registry e é lida uma vez por candidate: uma troca no meio não mistura versões.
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
        var asOf = time.GetUtcNow();
        var inserted = 0;
        foreach (var claim in candidate.Claims)
        {
            if (await InsertClaimAsync(connection, transaction, instrumentId, envelope, claim, asOf, cancellationToken))
                inserted++;
        }

        var paths = PathsToResolve(policy, instrument.Kind, candidate.Claims);
        var claims = await LoadClaimsAsync(connection, transaction, instrumentId, paths, cancellationToken);
        var current = await LoadOpenAsync(connection, transaction, instrumentId, paths, cancellationToken);
        var issuedOn = await LoadIssueDateAsync(connection, transaction, instrumentId, cancellationToken);
        var changes = new List<FieldChange>();
        var decisions = new List<FieldDecision>();
        DateOnly? statusFrom = null;

        foreach (var batch in Groups(policy, instrument.Kind, claims.Keys))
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

        if (inserted == 0 && changes.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return new CandidateApplyResult(false, null);
        }

        var pending = decisions.Any(decision => decision.Result.Outcome == ResolutionOutcome.Pending);
        var published = await HasCreatedAsync(connection, transaction, instrumentId, cancellationToken);
        if (pending && !published)
        {
            await SetStatusAsync(connection, transaction, instrumentId, nameof(InstrumentStatus.Pending), cancellationToken);
            await EnqueueConflictsAsync(connection, transaction, envelope, instrumentId, decisions, claims, asOf, cancellationToken);
            await ProjectReadModelAsync(connection, transaction, instrumentId, decisions, asOf, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new CandidateApplyResult(false, null);
        }

        string? eventType = null;
        if (changes.Count > 0)
        {
            eventType = await PublishAsync(
                connection,
                transaction,
                envelope,
                instrument,
                changes,
                asOf,
                statusFrom,
                cancellationToken);
        }

        await EnqueueConflictsAsync(connection, transaction, envelope, instrumentId, decisions, claims, asOf, cancellationToken);
        await ProjectReadModelAsync(connection, transaction, instrumentId, decisions, asOf, cancellationToken);
        if (eventType is not null)
            await EnqueueStateAsync(connection, transaction, envelope, instrumentId, asOf, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new CandidateApplyResult(eventType is not null, eventType);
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
        EventEnvelope<InstrumentCandidate> envelope,
        Guid instrumentId,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        var state = await stateReader.LoadAsync(connection, transaction, instrumentId, cancellationToken)
            ?? throw new InvalidOperationException($"Instrumento {instrumentId} publicado sem projeção de leitura.");
        await EnqueueAsync(
            connection,
            transaction,
            envelope,
            EventTypes.InstrumentState,
            state.InstrumentId,
            asOf,
            state,
            cancellationToken);
    }

    private static IReadOnlyList<string> PathsToResolve(
        FieldPolicySet policy,
        InstrumentKind kind,
        IReadOnlyList<CandidateClaim> incoming)
    {
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var claim in incoming)
        {
            if (string.IsNullOrWhiteSpace(claim.Path))
                continue;

            foreach (var path in policy.GroupOf(kind, claim.Path))
                paths.Add(path);
        }

        return paths.ToArray();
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
            SELECT kind, status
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
            reader.GetString(1));
    }

    private async Task<bool> InsertClaimAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        EventEnvelope<InstrumentCandidate> envelope,
        CandidateClaim claim,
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
            """,
            connection,
            transaction);
        existing.Parameters.AddWithValue("instrument_id", instrumentId);
        existing.Parameters.AddWithValue("path", claim.Path);
        existing.Parameters.AddWithValue("source_id", candidate.SourceId);
        existing.Parameters.AddWithValue("observed_at", candidate.ObservedAt);
        existing.Parameters.Add(Json("value", claim.Value));
        existing.Parameters.Add(Date("valid_from", validFrom));
        var found = await existing.ExecuteScalarAsync(cancellationToken);
        if (found is Guid)
            return false;

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO claim (
                claim_id, instrument_id, path, value, source_id,
                observed_at, recorded_at, confidence, valid_from, batch_id)
            VALUES (
                @claim_id, @instrument_id, @path, @value, @source_id,
                @observed_at, @recorded_at, @confidence, @valid_from, @batch_id)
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
        // Confiança omitida não é rejeição. A semente usa mínimo 0 e o Inoa não envia o score.
        insert.Parameters.AddWithValue("confidence", claim.Confidence ?? 1d);
        insert.Parameters.Add(Date("valid_from", validFrom));
        // O CorrelationId do candidate é o lote do Landing. Um replay que traz o mesmo claim
        // não grava linha nova, então o claim fica com o lote que o trouxe primeiro.
        insert.Parameters.Add(Text("batch_id", envelope.CorrelationId));
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return true;
    }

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
            SELECT claim_id, path, value::text, source_id, observed_at, recorded_at,
                   confidence, valid_from, valid_to, revoked, upstream_origin
            FROM claim
            WHERE instrument_id = @instrument_id AND path = ANY(@paths)
            """,
            connection,
            transaction);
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
                reader.IsDBNull(10) ? null : reader.GetString(10)));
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
        EventEnvelope<InstrumentCandidate> envelope,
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
            envelope,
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
                envelope,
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
            envelope,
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
        EventEnvelope<InstrumentCandidate> envelope,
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
            envelope,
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
        EventEnvelope<InstrumentCandidate> envelope,
        Guid instrumentId,
        IReadOnlyList<FieldDecision> decisions,
        IReadOnlyDictionary<string, List<ClaimRecord>> claims,
        DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        var byId = new Dictionary<Guid, ClaimRecord>();
        foreach (var claim in claims.Values.SelectMany(path => path))
            byId[claim.ClaimId] = claim;

        foreach (var decision in decisions)
        {
            if (decision.Result.Conflict is null)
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
                envelope,
                EventTypes.DqConflictDetected,
                instrumentId.ToString(),
                asOf,
                new DqConflictDetected(
                    instrumentId.ToString(),
                    decision.Path,
                    disputed,
                    decision.Result.Conflict.Reason),
                cancellationToken);
        }
    }

    private static async Task EnqueueAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        EventEnvelope<InstrumentCandidate> cause,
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
                correlation_id, causation_id, payload)
            VALUES (
                @event_id, @type, 1, @subject, @occurred_at,
                @correlation_id, @causation_id, @payload)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("event_id", Guid.CreateVersion7().ToString());
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("occurred_at", occurredAt);
        command.Parameters.Add(new NpgsqlParameter("correlation_id", NpgsqlDbType.Text)
        {
            Value = (object?)cause.CorrelationId ?? DBNull.Value,
        });
        command.Parameters.AddWithValue("causation_id", cause.EventId);
        command.Parameters.Add(Json("payload", JsonSerializer.SerializeToElement(data)));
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

    private sealed record InstrumentRow(Guid InstrumentId, InstrumentKind Kind, string Status);

    private sealed record OpenField(ResolvedField Field);

    private sealed record RegisterField(string Path, JsonElement Value);
}
