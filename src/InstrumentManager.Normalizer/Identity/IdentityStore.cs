using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Domain;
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

    public async Task<Guid> CreateAsync(
        SourceCapabilities source,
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
                source.SourceSystem,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return instrumentId;
    }

    public async Task AddAliasesAsync(
        SourceCapabilities source,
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
                source.SourceSystem,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<Guid> QuarantineAsync(
        SourceCapabilities source,
        string reason,
        IReadOnlyList<Guid> instrumentIds,
        DateTimeOffset recordedAt,
        InstrumentKind? kind,
        CancellationToken cancellationToken)
    {
        var quarantineId = Guid.CreateVersion7();
        var parties = instrumentIds.Distinct().ToArray();
        var (subject, conflict) = IdentityConflict.Create(quarantineId, source, reason, parties, kind);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await InsertQuarantineAsync(connection, transaction, quarantineId, source, reason, parties, recordedAt, cancellationToken);
        await InsertConflictAsync(connection, transaction, subject, conflict, recordedAt, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return quarantineId;
    }

    public async Task<Guid> PendAsync(
        SourceCapabilities source,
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
        command.Parameters.AddWithValue("source_system", source.SourceSystem);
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
        SourceCapabilities source,
        string reason,
        Guid[] instrumentIds,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO quarantine (quarantine_id, source_system, reason, instrument_ids, recorded_at)
            VALUES (@quarantine_id, @source_system, @reason, @instrument_ids, @recorded_at)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("quarantine_id", quarantineId);
        command.Parameters.AddWithValue("source_system", source.SourceSystem);
        command.Parameters.AddWithValue("reason", reason);
        command.Parameters.Add(new NpgsqlParameter("instrument_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        {
            Value = instrumentIds,
        });
        command.Parameters.AddWithValue("recorded_at", recordedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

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
                event_id, type, schema_version, subject, occurred_at, payload)
            VALUES (
                @event_id, @type, @schema_version, @subject, @occurred_at, @payload)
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
