using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Telemetry;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Normalizer.Identity;

internal sealed class IdentityStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<AliasCandidate>> FindAsync(
        IReadOnlyList<NormalizedIdentifier> identifiers,
        CancellationToken cancellationToken)
    {
        if (identifiers.Count == 0)
            return [];

        var types = identifiers.Select(identifier => identifier.Type.ToString()).ToArray();
        var values = identifiers.Select(identifier => identifier.Value).ToArray();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT a.instrument_id, a.id_type, a.id_value, a.valid_from, a.valid_to, i.segment, a.source_system
            FROM instrument_aliases a
            JOIN instrument i ON i.instrument_id = a.instrument_id
            WHERE a.instrument_id IN (
                SELECT instrument_id
                FROM instrument_aliases
                WHERE (id_type, id_value) IN (
                    SELECT * FROM unnest(@types, @values) AS key(id_type, id_value)))
            """,
            connection);
        command.Parameters.Add(TextArray("types", types));
        command.Parameters.Add(TextArray("values", values));

        var found = new List<AliasCandidate>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            found.Add(new AliasCandidate(
                reader.GetGuid(0),
                Enum.Parse<IdentifierType>(reader.GetString(1)),
                reader.GetString(2),
                null,
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(3) ? null : reader.GetFieldValue<DateOnly>(3),
                reader.IsDBNull(4) ? null : reader.GetFieldValue<DateOnly>(4),
                reader.GetString(6)));
        }

        return found;
    }

    public async Task<InstrumentKind> KindOfAsync(Guid instrumentId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT kind FROM instrument WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return await command.ExecuteScalarAsync(cancellationToken) is string kind
            ? Enum.Parse<InstrumentKind>(kind)
            : throw new InvalidOperationException($"Instrument '{instrumentId}' has aliases but does not exist.");
    }

    public async Task<Guid> CreateAsync(
        SourceProfile source,
        IdentityRequest request,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid? securityId = null;
        Guid? issuerId = request.IssuerId;
        if (request.Isin is not null)
        {
            securityId = await FindSecurityAsync(connection, transaction, request.Isin, cancellationToken);
            if (securityId is null)
            {
                issuerId ??= Guid.CreateVersion7();
                securityId = Guid.CreateVersion7();
                await InsertSecurityAsync(
                    connection,
                    transaction,
                    securityId.Value,
                    request.Isin,
                    request.ShareClass,
                    issuerId.Value,
                    cancellationToken);
            }
        }

        var instrumentId = Guid.CreateVersion7();
        await InsertInstrumentAsync(
            connection,
            transaction,
            instrumentId,
            request,
            securityId,
            issuerId,
            cancellationToken);

        foreach (var identifier in Distinct(identifiers))
        {
            await InsertAliasAsync(
                connection,
                transaction,
                instrumentId,
                identifier,
                source.SourceId,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return instrumentId;
    }

    public async Task AddAliasesAsync(
        SourceProfile source,
        Guid instrumentId,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var current = await CurrentKeysAsync(connection, transaction, instrumentId, cancellationToken);
        foreach (var identifier in Distinct(identifiers))
        {
            if (current.Contains((identifier.Type.ToString(), identifier.Value)))
                continue;

            await InsertAliasAsync(
                connection,
                transaction,
                instrumentId,
                identifier,
                source.SourceId,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<Guid> QuarantineAsync(
        SourceProfile source,
        string reason,
        IReadOnlyList<Guid> instrumentIds,
        DateTimeOffset recordedAt,
        InstrumentKind? kind,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        CancellationToken cancellationToken,
        string? instrumentName = null)
    {
        var quarantineId = Guid.CreateVersion7();
        var parties = instrumentIds.Distinct().ToArray();
        var (subject, conflict) = IdentityConflict.Create(quarantineId, source, reason, parties, kind, instrumentName);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await InsertQuarantineAsync(
            connection,
            transaction,
            quarantineId,
            source,
            reason,
            parties,
            recordedAt,
            identifiers,
            cancellationToken);
        await InsertConflictAsync(connection, transaction, subject, conflict, recordedAt, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return quarantineId;
    }

    /// <summary>
    /// Aplica <c>dq.resolved</c> de identidade: reatribui os aliases da quarentena ou só encerra o item.
    /// Categoria que não é Identity não mexe nos aliases. A reentrega do mesmo <c>EventId</c> não aplica de novo.
    /// </summary>
    public async Task<IReadOnlyList<NormalizedIdentifier>> ApplyResolvedAsync(
        EventEnvelope<DqResolved> envelope,
        DateTimeOffset appliedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var resolved = envelope.Data;
        ArgumentNullException.ThrowIfNull(resolved);
        var eventId = Required(envelope.EventId, nameof(envelope.EventId));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await TryBeginResolvedAsync(connection, transaction, eventId, appliedAt, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return [];
        }

        if (resolved.Category != DqCategory.Identity)
        {
            await transaction.CommitAsync(cancellationToken);
            return [];
        }

        _ = Required(resolved.IssueId, nameof(resolved.IssueId));
        var quarantine = await LockOpenQuarantineAsync(connection, transaction, resolved.InstrumentId, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Quarentena aberta não encontrada para o instrumento '{resolved.InstrumentId}'.");

        IReadOnlyList<NormalizedIdentifier> touched = [];
        if (IsAssign(resolved.Decision))
        {
            var target = ParseTarget(resolved.TargetInstrumentId);
            if (quarantine.InstrumentIds.Length > 0 && !quarantine.InstrumentIds.Contains(target))
            {
                throw new InvalidOperationException(
                    $"Instrumento '{target}' não está na quarentena '{quarantine.QuarantineId}'.");
            }

            var asOf = DateOnly.FromDateTime(appliedAt.UtcDateTime);
            await AssignAliasesAsync(
                connection,
                transaction,
                target,
                quarantine.SourceSystem,
                quarantine.Identifiers,
                asOf,
                cancellationToken);
            touched = quarantine.Identifiers;
            await MarkResolvedAsync(
                connection,
                transaction,
                quarantine.QuarantineId,
                resolved,
                target,
                appliedAt,
                cancellationToken);
        }
        else if (IsDismiss(resolved.Decision))
        {
            await MarkResolvedAsync(
                connection,
                transaction,
                quarantine.QuarantineId,
                resolved,
                targetInstrumentId: null,
                appliedAt,
                cancellationToken);
        }
        else
        {
            throw new InvalidOperationException(
                $"Decisão '{resolved.Decision}' não se aplica a conflito de identidade.");
        }

        await transaction.CommitAsync(cancellationToken);
        return touched;
    }

    public async Task<Guid> PendAsync(
        SourceProfile source,
        IdentityRequest request,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken)
    {
        var pendingId = Guid.CreateVersion7();
        var payload = JsonSerializer.Serialize(identifiers.Select(identifier => new
        {
            type = identifier.Type.ToString(),
            value = identifier.Value,
        }));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO pending_references (pending_id, source_system, kind, identifiers, recorded_at)
            VALUES (@pending_id, @source_system, @kind, @identifiers, @recorded_at)
            """,
            connection);
        command.Parameters.AddWithValue("pending_id", pendingId);
        command.Parameters.AddWithValue("source_system", source.SourceId);
        command.Parameters.AddWithValue("kind", request.Kind.ToString());
        command.Parameters.Add(new NpgsqlParameter("identifiers", NpgsqlDbType.Jsonb) { Value = payload });
        command.Parameters.AddWithValue("recorded_at", recordedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return pendingId;
    }

    private static async Task InsertQuarantineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid quarantineId,
        SourceProfile source,
        string reason,
        Guid[] instrumentIds,
        DateTimeOffset recordedAt,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO quarantine (
                quarantine_id, source_system, reason, instrument_ids, recorded_at, identifiers)
            VALUES (
                @quarantine_id, @source_system, @reason, @instrument_ids, @recorded_at, @identifiers)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("quarantine_id", quarantineId);
        command.Parameters.AddWithValue("source_system", source.SourceId);
        command.Parameters.AddWithValue("reason", reason);
        command.Parameters.Add(new NpgsqlParameter("instrument_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        {
            Value = instrumentIds,
        });
        command.Parameters.AddWithValue("recorded_at", recordedAt);
        command.Parameters.Add(new NpgsqlParameter("identifiers", NpgsqlDbType.Jsonb)
        {
            Value = SerializeIdentifiers(identifiers),
        });
        await command.ExecuteNonQueryAsync(cancellationToken);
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
            INSERT INTO normalizer_applied_dq_resolved (event_id, applied_at)
            VALUES (@event_id, @applied_at)
            ON CONFLICT (event_id) DO NOTHING
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.AddWithValue("applied_at", appliedAt);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static async Task<OpenQuarantine?> LockOpenQuarantineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string instrumentId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(instrumentId, out var key))
            throw new InvalidOperationException($"InstrumentId '{instrumentId}' não é um UUID.");

        await using var command = new NpgsqlCommand(
            """
            SELECT quarantine_id, source_system, instrument_ids, identifiers::text
            FROM quarantine
            WHERE resolved_at IS NULL
              AND (quarantine_id = @key OR @key = ANY (instrument_ids))
            ORDER BY recorded_at DESC
            LIMIT 1
            FOR UPDATE
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("key", key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new OpenQuarantine(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetFieldValue<Guid[]>(2),
            DeserializeIdentifiers(reader.GetString(3)));
    }

    private static async Task AssignAliasesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid targetInstrumentId,
        string sourceSystem,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        foreach (var identifier in Distinct(identifiers))
        {
            var owners = await CurrentOwnersAsync(
                connection, transaction, identifier, sourceSystem, cancellationToken);
            if (owners.Any(owner => owner.InstrumentId == targetInstrumentId))
                continue;

            if (IdentifierTypes.Scope(identifier.Type) != IdentifierScope.Paper)
            {
                foreach (var owner in owners)
                    await CloseAliasAsync(connection, transaction, owner.AliasId, asOf, cancellationToken);
            }

            await InsertAliasAsync(
                connection,
                transaction,
                targetInstrumentId,
                identifier with { ValidFrom = asOf, ValidTo = null },
                sourceSystem,
                cancellationToken);
        }
    }

    private static async Task<IReadOnlyList<AliasOwner>> CurrentOwnersAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        NormalizedIdentifier identifier,
        string sourceSystem,
        CancellationToken cancellationToken)
    {
        var scoped = IdentifierTypes.Scope(identifier.Type) == IdentifierScope.Source;
        await using var command = new NpgsqlCommand(
            scoped
                ? """
                  SELECT alias_id, instrument_id
                  FROM instrument_aliases
                  WHERE id_type = @id_type AND id_value = @id_value
                    AND source_system = @source_system AND valid_to IS NULL
                  """
                : """
                  SELECT alias_id, instrument_id
                  FROM instrument_aliases
                  WHERE id_type = @id_type AND id_value = @id_value AND valid_to IS NULL
                  """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id_type", identifier.Type.ToString());
        command.Parameters.AddWithValue("id_value", identifier.Value);
        if (scoped)
            command.Parameters.AddWithValue("source_system", sourceSystem);

        var owners = new List<AliasOwner>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            owners.Add(new AliasOwner(reader.GetGuid(0), reader.GetGuid(1)));

        return owners;
    }

    private static async Task CloseAliasAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid aliasId,
        DateOnly validTo,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE instrument_aliases
            SET valid_to = @valid_to
            WHERE alias_id = @alias_id AND valid_to IS NULL
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("alias_id", aliasId);
        command.Parameters.Add(new NpgsqlParameter("valid_to", NpgsqlDbType.Date) { Value = validTo });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task MarkResolvedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid quarantineId,
        DqResolved resolved,
        Guid? targetInstrumentId,
        DateTimeOffset resolvedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE quarantine
            SET resolved_at = @resolved_at,
                issue_id = @issue_id,
                decision = @decision,
                target_instrument_id = @target_instrument_id
            WHERE quarantine_id = @quarantine_id AND resolved_at IS NULL
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("quarantine_id", quarantineId);
        command.Parameters.AddWithValue("resolved_at", resolvedAt);
        command.Parameters.AddWithValue("issue_id", (object?)BlankToNull(resolved.IssueId) ?? DBNull.Value);
        command.Parameters.AddWithValue("decision", resolved.Decision);
        command.Parameters.AddWithValue("target_instrument_id", (object?)targetInstrumentId ?? DBNull.Value);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException($"Quarentena '{quarantineId}' já estava resolvida.");
    }

    private static bool IsAssign(string decision) =>
        string.Equals(decision, "AssignInstrument", StringComparison.Ordinal);

    private static bool IsDismiss(string decision) =>
        string.Equals(decision, "Dismiss", StringComparison.Ordinal);

    private static Guid ParseTarget(string? targetInstrumentId)
    {
        if (string.IsNullOrWhiteSpace(targetInstrumentId) || !Guid.TryParse(targetInstrumentId, out var target))
            throw new InvalidOperationException("dq.resolved de identidade precisa do TargetInstrumentId.");

        return target;
    }

    private static string Required(string? value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"'{name}' é obrigatório no dq.resolved.")
            : value;

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string SerializeIdentifiers(IReadOnlyList<NormalizedIdentifier> identifiers) =>
        JsonSerializer.Serialize(Distinct(identifiers).Select(identifier => new StoredIdentifier(
            identifier.Type.ToString(),
            identifier.Value,
            identifier.SourceSystem,
            identifier.Venue,
            identifier.ValidFrom,
            identifier.ValidTo)));

    private static IReadOnlyList<NormalizedIdentifier> DeserializeIdentifiers(string json)
    {
        var stored = JsonSerializer.Deserialize<StoredIdentifier[]>(json) ?? [];
        return stored
            .Select(identifier => new NormalizedIdentifier(
                Enum.Parse<IdentifierType>(identifier.Type),
                identifier.Value,
                identifier.SourceSystem,
                identifier.Venue,
                identifier.ValidFrom,
                identifier.ValidTo))
            .ToArray();
    }

    private sealed record OpenQuarantine(
        Guid QuarantineId,
        string SourceSystem,
        Guid[] InstrumentIds,
        IReadOnlyList<NormalizedIdentifier> Identifiers);

    private sealed record AliasOwner(Guid AliasId, Guid InstrumentId);

    private sealed record StoredIdentifier(
        string Type,
        string Value,
        string? SourceSystem,
        string? Venue,
        DateOnly? ValidFrom,
        DateOnly? ValidTo);

    private static async Task InsertConflictAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string subject,
        DqConflictDetected conflict,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO normalizer_outbox (
                event_id, type, schema_version, subject, occurred_at, payload, trace_parent)
            VALUES (
                @event_id, @type, @schema_version, @subject, @occurred_at, @payload, @trace_parent)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("event_id", Guid.CreateVersion7().ToString());
        command.Parameters.AddWithValue("type", EventTypes.DqConflictDetected);
        command.Parameters.AddWithValue("schema_version", SchemaFiles.LatestOf(EventTypes.DqConflictDetected).Version);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("occurred_at", recordedAt);
        command.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb)
        {
            Value = JsonSerializer.Serialize(conflict),
        });
        command.Parameters.AddWithValue("trace_parent", (object?)PipelineTracing.CurrentTraceParent() ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<Guid?> FindSecurityAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string isin,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT security_id FROM security WHERE isin = @isin",
            connection,
            transaction);
        command.Parameters.AddWithValue("isin", isin);
        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        return scalar is Guid securityId ? securityId : null;
    }

    private static async Task InsertSecurityAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid securityId,
        string isin,
        string? shareClass,
        Guid issuerId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO security (security_id, isin, share_class, issuer_id)
            VALUES (@security_id, @isin, @share_class, @issuer_id)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("security_id", securityId);
        command.Parameters.AddWithValue("isin", isin);
        command.Parameters.AddWithValue("share_class", (object?)shareClass ?? DBNull.Value);
        command.Parameters.AddWithValue("issuer_id", issuerId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InsertInstrumentAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        IdentityRequest request,
        Guid? securityId,
        Guid? issuerId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO instrument (
                instrument_id, kind, subtype, status, name, currency, security_id, issuer_id, segment)
            VALUES (
                @instrument_id, @kind, @subtype, @status, @name, @currency, @security_id, @issuer_id, @segment)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("kind", request.Kind.ToString());
        command.Parameters.AddWithValue("subtype", (object?)request.Subtype ?? DBNull.Value);
        command.Parameters.AddWithValue("status", nameof(InstrumentStatus.Active));
        command.Parameters.AddWithValue("name", request.Name);
        command.Parameters.AddWithValue("currency", request.Currency);
        command.Parameters.AddWithValue("security_id", (object?)securityId ?? DBNull.Value);
        command.Parameters.AddWithValue("issuer_id", (object?)issuerId ?? DBNull.Value);
        command.Parameters.AddWithValue("segment", (object?)request.Segment ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InsertAliasAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        NormalizedIdentifier identifier,
        string sourceSystem,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO instrument_aliases (
                alias_id, instrument_id, id_type, id_value, source_system, valid_from, valid_to)
            VALUES (
                @alias_id, @instrument_id, @id_type, @id_value, @source_system, @valid_from, @valid_to)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("alias_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("id_type", identifier.Type.ToString());
        command.Parameters.AddWithValue("id_value", identifier.Value);
        command.Parameters.AddWithValue("source_system", sourceSystem);
        command.Parameters.Add(new NpgsqlParameter("valid_from", NpgsqlDbType.Date)
        {
            Value = (object?)identifier.ValidFrom ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("valid_to", NpgsqlDbType.Date)
        {
            Value = (object?)identifier.ValidTo ?? DBNull.Value,
        });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<HashSet<(string Type, string Value)>> CurrentKeysAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id_type, id_value
            FROM instrument_aliases
            WHERE instrument_id = @instrument_id AND valid_to IS NULL
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);

        var keys = new HashSet<(string Type, string Value)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            keys.Add((reader.GetString(0), reader.GetString(1)));

        return keys;
    }

    private static IReadOnlyList<NormalizedIdentifier> Distinct(IReadOnlyList<NormalizedIdentifier> identifiers) =>
        identifiers
            .GroupBy(identifier => (identifier.Type, identifier.Value))
            .Select(group => group.First())
            .ToArray();

    private static NpgsqlParameter TextArray(string name, string[] values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values };
}
