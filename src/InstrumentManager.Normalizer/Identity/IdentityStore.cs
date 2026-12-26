using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Outbox;
using InstrumentManager.Normalizer.Pending;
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
            SELECT a.instrument_id, a.id_type, a.id_value, a.valid_from, a.valid_to, i.segment, a.source_system, i.market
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
                reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7)));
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

        var known = await KnownKeysAsync(connection, transaction, instrumentId, cancellationToken);
        foreach (var identifier in Distinct(identifiers))
        {
            if (known.Contains((identifier.Type.ToString(), identifier.Value)))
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

    public async Task<bool> TakeLineAsync(
        Guid instrumentId,
        string sourceId,
        TradingLine line,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // The insert decides who is first; the lock makes concurrent batches compare one at a time.
        var taken = await WriteLineAsync(
            connection,
            transaction,
            """
            INSERT INTO instrument_current_line (instrument_id, source_system, line_id, reported_on, trading_start)
            VALUES (@instrument_id, @source_system, @line_id, @reported_on, @trading_start)
            ON CONFLICT (instrument_id, source_system) DO NOTHING
            """,
            instrumentId,
            sourceId,
            line,
            cancellationToken);
        if (!taken)
        {
            var current = await LockLineAsync(connection, transaction, instrumentId, sourceId, cancellationToken);
            taken = line.CanReplace(current);
            if (line.IsNewerThan(current))
            {
                await WriteLineAsync(
                    connection,
                    transaction,
                    """
                    UPDATE instrument_current_line
                    SET line_id = @line_id, reported_on = @reported_on, trading_start = @trading_start
                    WHERE instrument_id = @instrument_id AND source_system = @source_system
                    """,
                    instrumentId,
                    sourceId,
                    line,
                    cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return taken;
    }

    private static async Task<TradingLine> LockLineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        string sourceId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT line_id, reported_on, trading_start
            FROM instrument_current_line
            WHERE instrument_id = @instrument_id AND source_system = @source_system
            FOR UPDATE
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("source_system", sourceId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException($"Instrument '{instrumentId}' has no current line for '{sourceId}'.");

        return new TradingLine(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetFieldValue<DateOnly>(1),
            reader.IsDBNull(2) ? null : reader.GetFieldValue<DateOnly>(2));
    }

    private static async Task<bool> WriteLineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        Guid instrumentId,
        string sourceId,
        TradingLine line,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("source_system", sourceId);
        command.Parameters.AddWithValue("line_id", line.Id);
        command.Parameters.Add(new NpgsqlParameter("reported_on", NpgsqlDbType.Date)
        {
            Value = (object?)line.ReportedOn ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("trading_start", NpgsqlDbType.Date)
        {
            Value = (object?)line.TradingStart ?? DBNull.Value,
        });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>
    /// Põe a linha em quarentena e publica o conflito. A mesma linha reenviada continua na quarentena aberta, com o mesmo
    /// id, para o reenvio não invalidar o que o curador está vendo.
    /// </summary>
    public async Task<Guid> QuarantineAsync(
        SourceProfile source,
        string reason,
        IReadOnlyList<Guid> instrumentIds,
        DateTimeOffset recordedAt,
        QuarantinedLine line,
        CancellationToken cancellationToken,
        bool canCreateInstrument = false)
    {
        var parties = instrumentIds.Distinct().ToArray();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var open = await FindSameLineAsync(
            connection, transaction, source, reason, parties, line.Identifiers, cancellationToken);
        var quarantineId = open?.QuarantineId ?? Guid.CreateVersion7();
        if (open is null)
        {
            await InsertQuarantineAsync(
                connection,
                transaction,
                quarantineId,
                source,
                reason,
                parties,
                recordedAt,
                line.Identifiers,
                cancellationToken);
        }
        else
        {
            // The first instrument is the key of the issue: keep the order of the first conflict.
            parties = open.InstrumentIds;
        }

        var (subject, conflict) = IdentityConflict.Create(
            quarantineId,
            source,
            reason,
            await DescribeAsync(connection, transaction, source, parties, cancellationToken),
            line.Identifiers.Count == 0 ? null : line.Describe(),
            canCreateInstrument);
        await IdentityOutboxSql.InsertAsync(
            connection, transaction, EventTypes.DqConflictDetected, subject, recordedAt, null, conflict, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return quarantineId;
    }

    /// <summary>
    /// O curador já disse que esta linha não é nenhum dos instrumentos. Vale para o ticker e o ISIN que ele viu;
    /// instrumento que não estava na quarentena pede outra decisão.
    /// </summary>
    public async Task<bool> IsDecidedAsNewAsync(
        SourceProfile source,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        IReadOnlyList<Guid> instrumentIds,
        CancellationToken cancellationToken)
    {
        var line = identifiers
            .Where(identifier => identifier.Type is IdentifierType.TICKER or IdentifierType.ISIN)
            .Select(identifier => new { Type = identifier.Type.ToString(), identifier.Value });

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM quarantine
                WHERE decision = @decision
                  AND source_system = @source_system
                  AND instrument_ids @> @instrument_ids
                  AND identifiers @> @line)
            """,
            connection);
        command.Parameters.AddWithValue("decision", DqResolved.CreateInstrument);
        command.Parameters.AddWithValue("source_system", source.SourceId);
        command.Parameters.Add(new NpgsqlParameter("instrument_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        {
            Value = instrumentIds.ToArray(),
        });
        command.Parameters.Add(new NpgsqlParameter("line", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(line) });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Aplica <c>dq.resolved</c> de identidade à quarentena que o curador viu, e só a ela: reatribui os aliases ou só
    /// encerra o item. As outras quarentenas do instrumento continuam abertas até a fonte reenviar a linha. A decisão de
    /// que é outro instrumento fica na quarentena, e o próximo lote da fonte o cria.
    /// O descarte de uma referência pendente apaga o item que esperava. As outras categorias não mudam nada. A reentrega do mesmo <c>EventId</c> não aplica de novo.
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

        if (resolved.Category == DqCategory.PendingReference && IsDismiss(resolved.Decision))
            await DropPendingAsync(connection, transaction, resolved.InstrumentId, cancellationToken);

        if (resolved.Category != DqCategory.Identity)
        {
            await transaction.CommitAsync(cancellationToken);
            return [];
        }

        _ = Required(resolved.IssueId, nameof(resolved.IssueId));
        var quarantine = await LockQuarantineAsync(connection, transaction, resolved.QuarantineId, cancellationToken)
            ?? throw new InvalidOperationException($"Quarentena '{resolved.QuarantineId}' não encontrada.");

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
            var previous = await AssignAliasesAsync(
                connection,
                transaction,
                target,
                quarantine.SourceSystem,
                quarantine.Identifiers,
                asOf,
                cancellationToken);
            touched = [.. quarantine.Identifiers, .. previous];
            await MarkResolvedAsync(
                connection,
                transaction,
                quarantine.QuarantineId,
                resolved,
                target,
                appliedAt,
                cancellationToken);
        }
        else if (IsDismiss(resolved.Decision) || IsCreate(resolved.Decision))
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

    /// <summary>The instruments as the Normalizer knows them, with the codes in effect, the most recent first.</summary>
    private static async Task<IReadOnlyList<(Guid InstrumentId, IdentityParty Party)>> DescribeAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SourceProfile source,
        Guid[] instrumentIds,
        CancellationToken cancellationToken)
    {
        if (instrumentIds.Length == 0)
            return [];

        // Code of another source says nothing to who compares this one.
        await using var command = new NpgsqlCommand(
            """
            SELECT i.instrument_id, i.name, i.kind, i.market, i.segment, l.line_id, a.id_type, a.id_value
            FROM unnest(@ids) WITH ORDINALITY AS party(instrument_id, position)
            JOIN instrument i ON i.instrument_id = party.instrument_id
            LEFT JOIN instrument_current_line l ON l.instrument_id = i.instrument_id AND l.source_system = @source
            LEFT JOIN instrument_aliases a ON a.instrument_id = i.instrument_id
                AND a.valid_to IS NULL
                AND (a.id_type <> ALL (@source_types) OR a.source_system = @source)
            ORDER BY party.position, a.id_type, a.valid_from DESC NULLS LAST, a.id_value
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = instrumentIds });
        command.Parameters.Add(TextArray(
            "source_types", IdentifierTypes.WithScope(IdentifierScope.Source).Select(type => type.ToString()).ToArray()));
        command.Parameters.AddWithValue("source", source.SourceId);

        var parties = new List<(Guid InstrumentId, IdentityParty Party)>();
        var codes = new List<IdentityCode>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var instrumentId = reader.GetGuid(0);
            if (parties.Count == 0 || parties[^1].InstrumentId != instrumentId)
            {
                codes = [];
                parties.Add((instrumentId, new IdentityParty(
                    reader.GetString(1), reader.GetString(2), Text(reader, 3), Text(reader, 4), Text(reader, 5), codes)));
            }

            if (!reader.IsDBNull(6))
                codes.Add(new IdentityCode(reader.GetString(6), reader.GetString(7)));
        }

        return parties;
    }

    private static string? Text(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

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

    /// <summary>
    /// The open quarantine of the same line. A mapping that did not reach a line has no identifiers to compare, so it
    /// is never the same.
    /// </summary>
    private static async Task<QuarantineRow?> FindSameLineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SourceProfile source,
        string reason,
        Guid[] instrumentIds,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        CancellationToken cancellationToken)
    {
        if (identifiers.Count == 0)
            return null;

        await using var command = new NpgsqlCommand(
            """
            SELECT quarantine_id, source_system, instrument_ids, identifiers::text
            FROM quarantine
            WHERE resolved_at IS NULL
              AND source_system = @source_system
              AND reason = @reason
              AND instrument_ids @> @instrument_ids AND instrument_ids <@ @instrument_ids
              AND identifiers = @identifiers
            ORDER BY recorded_at
            LIMIT 1
            FOR UPDATE
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("source_system", source.SourceId);
        command.Parameters.AddWithValue("reason", reason);
        command.Parameters.Add(new NpgsqlParameter("instrument_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        {
            Value = instrumentIds,
        });
        command.Parameters.Add(new NpgsqlParameter("identifiers", NpgsqlDbType.Jsonb)
        {
            Value = SerializeIdentifiers(identifiers),
        });
        return await ReadQuarantineAsync(command, cancellationToken);
    }

    /// <summary>
    /// A closed quarantine is accepted: when the source resends the line before the decision gets here, the issue
    /// reopens on the same quarantine, and the last decision of the curator is the one that holds.
    /// </summary>
    private static async Task<QuarantineRow?> LockQuarantineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string? quarantineId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(quarantineId, out var key))
            throw new InvalidOperationException($"QuarantineId '{quarantineId}' não é um UUID.");

        await using var command = new NpgsqlCommand(
            """
            SELECT quarantine_id, source_system, instrument_ids, identifiers::text
            FROM quarantine
            WHERE quarantine_id = @key
            FOR UPDATE
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("key", key);
        return await ReadQuarantineAsync(command, cancellationToken);
    }

    private static async Task<QuarantineRow?> ReadQuarantineAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new QuarantineRow(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetFieldValue<Guid[]>(2),
            DeserializeIdentifiers(reader.GetString(3)));
    }

    /// <returns>The tickers the instrument gave up, for the caller to forget them too.</returns>
    private static async Task<IReadOnlyList<NormalizedIdentifier>> AssignAliasesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid targetInstrumentId,
        string sourceSystem,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var change = await FindTickerChangeAsync(
            connection, transaction, targetInstrumentId, sourceSystem, identifiers, asOf, cancellationToken);
        var previous = change is { IsOlderLine: false }
            ? await CloseTickersAsync(connection, transaction, targetInstrumentId, change.On, cancellationToken)
            : [];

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
                change is null ? identifier with { ValidFrom = asOf, ValidTo = null } : change.Date(identifier, asOf),
                sourceSystem,
                cancellationToken);
        }

        return previous;
    }

    /// <summary>
    /// The exchange gave the line of the instrument a new ticker: neither the ticker nor the security id had an owner.
    /// Null when it is any other conflict, and in fixed income, where a bond may trade under many tickers.
    /// </summary>
    private static async Task<TickerChange?> FindTickerChangeAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        string sourceSystem,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        DateOnly decidedOn,
        CancellationToken cancellationToken)
    {
        var ticker = identifiers.FirstOrDefault(identifier => identifier.Type == IdentifierType.TICKER);
        var securityId = identifiers.FirstOrDefault(identifier => identifier.Type == IdentifierType.B3_SECURITY_ID);
        if (ticker is null || securityId is null)
            return null;

        foreach (var identifier in new[] { ticker, securityId })
        {
            if ((await CurrentOwnersAsync(connection, transaction, identifier, sourceSystem, cancellationToken)).Count > 0)
                return null;
        }

        await using var command = new NpgsqlCommand(
            """
            SELECT i.kind, l.trading_start
            FROM instrument i
            LEFT JOIN instrument_current_line l ON l.instrument_id = i.instrument_id AND l.source_system = @source_system
            WHERE i.instrument_id = @instrument_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("source_system", sourceSystem);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || Enum.Parse<InstrumentKind>(reader.GetString(0)).IsFixedIncome())
            return null;

        // The source also sends old lines, so the ticker in conflict may be the one that was replaced.
        DateOnly? currentStart = reader.IsDBNull(1) ? null : reader.GetFieldValue<DateOnly>(1);
        return securityId.ValidFrom < currentStart
            ? new TickerChange(currentStart.Value, IsOlderLine: true)
            : new TickerChange(securityId.ValidFrom ?? decidedOn, IsOlderLine: false);
    }

    private static async Task<IReadOnlyList<NormalizedIdentifier>> CloseTickersAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        DateOnly validTo,
        CancellationToken cancellationToken)
    {
        // A ticker that came in after the change ends on the day it started.
        await using var command = new NpgsqlCommand(
            """
            UPDATE instrument_aliases
            SET valid_to = greatest(@valid_to, valid_from)
            WHERE instrument_id = @instrument_id AND id_type = @ticker_type AND valid_to IS NULL
            RETURNING id_value, source_system
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("ticker_type", nameof(IdentifierType.TICKER));
        command.Parameters.Add(new NpgsqlParameter("valid_to", NpgsqlDbType.Date) { Value = validTo });

        var closed = new List<NormalizedIdentifier>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            closed.Add(new NormalizedIdentifier(
                IdentifierType.TICKER, reader.GetString(0), reader.GetString(1), null, null, validTo));
        }

        return closed;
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
            WHERE quarantine_id = @quarantine_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("quarantine_id", quarantineId);
        command.Parameters.AddWithValue("resolved_at", resolvedAt);
        command.Parameters.AddWithValue("issue_id", (object?)BlankToNull(resolved.IssueId) ?? DBNull.Value);
        command.Parameters.AddWithValue("decision", resolved.Decision);
        command.Parameters.AddWithValue("target_instrument_id", (object?)targetInstrumentId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static bool IsAssign(string decision) =>
        string.Equals(decision, DqResolved.AssignInstrument, StringComparison.Ordinal);

    private static bool IsCreate(string decision) =>
        string.Equals(decision, DqResolved.CreateInstrument, StringComparison.Ordinal);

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

    private sealed record QuarantineRow(
        Guid QuarantineId,
        string SourceSystem,
        Guid[] InstrumentIds,
        IReadOnlyList<NormalizedIdentifier> Identifiers);

    private sealed record AliasOwner(Guid AliasId, Guid InstrumentId);

    /// <param name="On">First trading day of the line with the newer ticker.</param>
    /// <param name="IsOlderLine">The line in conflict has the ticker that was replaced, not the new one.</param>
    private sealed record TickerChange(DateOnly On, bool IsOlderLine)
    {
        public NormalizedIdentifier Date(NormalizedIdentifier identifier, DateOnly decidedOn) => identifier.Type switch
        {
            IdentifierType.TICKER when IsOlderLine => identifier with { ValidFrom = null, ValidTo = On },
            IdentifierType.TICKER => identifier with { ValidFrom = On, ValidTo = null },
            IdentifierType.B3_SECURITY_ID => identifier with { ValidFrom = identifier.ValidFrom ?? decidedOn, ValidTo = null },
            _ => identifier with { ValidFrom = decidedOn, ValidTo = null },
        };
    }

    private sealed record StoredIdentifier(
        string Type,
        string Value,
        string? SourceSystem,
        string? Venue,
        DateOnly? ValidFrom,
        DateOnly? ValidTo);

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
                instrument_id, kind, subtype, status, name, currency, security_id, issuer_id, segment, market)
            VALUES (
                @instrument_id, @kind, @subtype, @status, @name, @currency, @security_id, @issuer_id, @segment, @market)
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
        command.Parameters.AddWithValue("market", (object?)request.Market ?? DBNull.Value);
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

        if (identifier.ValidTo is null)
            await WakePendingAsync(connection, transaction, PendingAliasKey.Of(identifier, sourceSystem), cancellationToken);
    }

    /// <summary>In the transaction of the alias, so that an item never misses it.</summary>
    private static async Task WakePendingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string aliasKey,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE pending_references SET marks = marks + 1 WHERE alias_keys @> ARRAY[@alias_key]",
            connection,
            transaction);
        command.Parameters.AddWithValue("alias_key", aliasKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task DropPendingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string itemKey,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "DELETE FROM pending_references WHERE source_system || ':' || item_type || ':' || item_key = @item_key",
            connection,
            transaction);
        command.Parameters.AddWithValue("item_key", itemKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// The aliases in effect, and every ticker the instrument has had: an old line that the source sends again does not
    /// bring back the ticker it lost.
    /// </summary>
    private static async Task<HashSet<(string Type, string Value)>> KnownKeysAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id_type, id_value
            FROM instrument_aliases
            WHERE instrument_id = @instrument_id AND (valid_to IS NULL OR id_type = @ticker_type)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("ticker_type", nameof(IdentifierType.TICKER));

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
