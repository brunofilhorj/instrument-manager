using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Quality.Issues;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Quality.Persistence;

/// <summary>SQL da issue e do histórico. A trava da linha cabe a quem chama, na transação da decisão.</summary>
internal static class IssueSql
{
    private const string Columns =
        """
        issue_id, instrument_id, path, category, status, criticality, instrument_kind,
        reason, claims::text, assignee, opened_at, updated_at, cause_event_id, correlation_id,
        decided_by, decision, winning_claim_id, decision_value::text, valid_to, target_instrument_id,
        sla_stage, instrument_name, enrichment_item_id, decision_reason, can_create_instrument, incoming::text,
        quarantine_id
        """;

    public static async Task<Issue?> LockOpenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string instrumentId,
        string path,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT {Columns}
            FROM issue
            WHERE instrument_id = @instrumentId AND path = @path AND status IN ('Open', 'Assigned')
            FOR UPDATE
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrumentId", instrumentId);
        command.Parameters.AddWithValue("path", path);
        return await ReadSingleAsync(command, cancellationToken);
    }

    public static async Task<Issue?> LockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid issueId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT {Columns} FROM issue WHERE issue_id = @issueId FOR UPDATE",
            connection,
            transaction);
        command.Parameters.AddWithValue("issueId", issueId);
        return await ReadSingleAsync(command, cancellationToken);
    }

    public static async Task InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Issue issue,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO issue (
                issue_id, instrument_id, path, category, status, criticality, instrument_kind,
                reason, claims, assignee, opened_at, updated_at, cause_event_id, correlation_id,
                decided_by, decision, winning_claim_id, decision_value, valid_to, target_instrument_id,
                sla_stage, instrument_name, enrichment_item_id, decision_reason, can_create_instrument, incoming,
                quarantine_id)
            VALUES (
                @issueId, @instrumentId, @path, @category, @status, @criticality, @instrumentKind,
                @reason, @claims, @assignee, @openedAt, @updatedAt, @causeEventId, @correlationId,
                @decidedBy, @decision, @winningClaimId, @decisionValue, @validTo, @targetInstrumentId,
                @slaStage, @instrumentName, @enrichmentItemId, @decisionReason, @canCreateInstrument, @incoming,
                @quarantineId)
            """,
            connection,
            transaction);
        Bind(command, issue);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task UpdateObservationAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Issue issue,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE issue
            SET category = @category,
                criticality = @criticality,
                instrument_kind = @instrumentKind,
                instrument_name = @instrumentName,
                reason = @reason,
                claims = @claims,
                enrichment_item_id = @enrichmentItemId,
                can_create_instrument = @canCreateInstrument,
                incoming = @incoming,
                quarantine_id = @quarantineId,
                updated_at = @updatedAt
            WHERE issue_id = @issueId
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("issueId", issue.IssueId);
        command.Parameters.AddWithValue("category", issue.Category.ToString());
        command.Parameters.AddWithValue("criticality", DbValue(issue.Criticality?.ToString()));
        command.Parameters.AddWithValue("instrumentKind", DbValue(issue.InstrumentKind));
        command.Parameters.AddWithValue("instrumentName", DbValue(issue.InstrumentName));
        command.Parameters.AddWithValue("enrichmentItemId", DbValue(issue.EnrichmentItemId));
        command.Parameters.AddWithValue("canCreateInstrument", issue.CanCreateInstrument);
        command.Parameters.Add(JsonParameter("incoming", issue.Incoming?.GetRawText()));
        command.Parameters.AddWithValue("quarantineId", DbValue(issue.QuarantineId));
        command.Parameters.AddWithValue("reason", issue.Reason);
        command.Parameters.Add(JsonParameter("claims", ClaimsJson(issue.Claims)));
        command.Parameters.AddWithValue("updatedAt", issue.UpdatedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task UpdateAssignmentAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid issueId,
        string assignee,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE issue
            SET status = 'Assigned', assignee = @assignee, updated_at = @updatedAt
            WHERE issue_id = @issueId
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("issueId", issueId);
        command.Parameters.AddWithValue("assignee", assignee);
        command.Parameters.AddWithValue("updatedAt", updatedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task UpdateDecisionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Issue issue,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE issue
            SET status = @status,
                decided_by = @decidedBy,
                decision = @decision,
                decision_reason = @decisionReason,
                winning_claim_id = @winningClaimId,
                decision_value = @decisionValue,
                valid_to = @validTo,
                target_instrument_id = @targetInstrumentId,
                updated_at = @updatedAt
            WHERE issue_id = @issueId
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("issueId", issue.IssueId);
        command.Parameters.AddWithValue("status", issue.Status.ToString());
        command.Parameters.AddWithValue("decidedBy", issue.DecidedBy!);
        command.Parameters.AddWithValue("decision", issue.Decision!);
        command.Parameters.AddWithValue("decisionReason", DbValue(issue.DecisionReason));
        command.Parameters.AddWithValue("winningClaimId", DbValue(issue.WinningClaimId));
        command.Parameters.Add(JsonParameter("decisionValue", issue.DecisionValue?.GetRawText()));
        command.Parameters.AddWithValue("validTo", issue.ValidTo is { } validTo ? validTo : DBNull.Value);
        command.Parameters.AddWithValue("targetInstrumentId", DbValue(issue.TargetInstrumentId));
        command.Parameters.AddWithValue("updatedAt", issue.UpdatedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task InsertEventAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid issueId,
        string? eventId,
        string action,
        string actor,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO issue_event (issue_id, event_id, action, actor, recorded_at)
            VALUES (@issueId, @eventId, @action, @actor, @recordedAt)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("issueId", issueId);
        command.Parameters.AddWithValue("eventId", DbValue(eventId));
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("recordedAt", recordedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<IReadOnlyList<IssueEvent>> ListEventsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid issueId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT issue_event_id, issue_id, event_id, action, actor, recorded_at
            FROM issue_event
            WHERE issue_id = @issueId
            ORDER BY issue_event_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("issueId", issueId);
        var events = new List<IssueEvent>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            events.Add(ReadEvent(reader));

        return events;
    }

    public static async Task<IReadOnlyList<Issue>> ListAsync(
        NpgsqlConnection connection,
        IssueFilter filter,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand { Connection = connection };
        var where = new List<string>();
        AddFilter(command, where, "status", filter.Status?.ToString());
        AddFilter(command, where, "category", filter.Category?.ToString());
        AddFilter(command, where, "criticality", filter.Criticality?.ToString());
        AddFilter(command, where, "instrument_id", filter.InstrumentId, "instrumentId");
        AddFilter(command, where, "path", filter.Path);
        AddFilter(command, where, "assignee", filter.Assignee);
        var clause = where.Count == 0 ? "" : "WHERE " + string.Join(" AND ", where);
        command.CommandText = $"SELECT {Columns} FROM issue {clause} ORDER BY opened_at, issue_id";

        var issues = new List<Issue>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            issues.Add(ReadIssue(reader));

        return issues;
    }

    public static async Task<IReadOnlyList<Issue>> ListOpenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT {Columns}
            FROM issue
            WHERE status IN ('Open', 'Assigned')
            ORDER BY opened_at, issue_id
            FOR UPDATE
            """,
            connection,
            transaction);
        var issues = new List<Issue>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            issues.Add(ReadIssue(reader));

        return issues;
    }

    public static async Task UpdateSlaStageAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid issueId,
        EscalationStage stage,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE issue
            SET sla_stage = @slaStage, updated_at = @updatedAt
            WHERE issue_id = @issueId
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("issueId", issueId);
        command.Parameters.AddWithValue("slaStage", stage.ToString());
        command.Parameters.AddWithValue("updatedAt", updatedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Último descarte de uma issue do par, ou nulo.</summary>
    public static async Task<DateTimeOffset?> LastDismissedAtAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string instrumentId,
        string path,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT MAX(event.recorded_at)
            FROM issue_event event
            JOIN issue ON issue.issue_id = event.issue_id
            WHERE issue.instrument_id = @instrumentId AND issue.path = @path AND event.action = @action
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrumentId", instrumentId);
        command.Parameters.AddWithValue("path", path);
        command.Parameters.AddWithValue("action", IssueActions.Dismissed);
        return await command.ExecuteScalarAsync(cancellationToken) is DateTime utc ? new DateTimeOffset(utc) : null;
    }

    public static async Task UpdateReasonAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid issueId,
        string reason,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE issue SET reason = @reason, updated_at = @updatedAt WHERE issue_id = @issueId",
            connection,
            transaction);
        command.Parameters.AddWithValue("issueId", issueId);
        command.Parameters.AddWithValue("reason", reason);
        command.Parameters.AddWithValue("updatedAt", updatedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<IReadOnlyDictionary<string, long>> CountOpenBySlaStageAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT COALESCE(sla_stage, 'None'), COUNT(*)
            FROM issue
            WHERE status IN ('Open', 'Assigned')
            GROUP BY 1
            """,
            connection);
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            counts[reader.GetString(0)] = reader.GetInt64(1);

        return counts;
    }

    /// <summary>Conflitos abertos de campo e de identidade por criticidade; o frescor da fonte fica de fora.</summary>
    public static async Task<IReadOnlyDictionary<string, long>> CountOpenConflictsByCriticalityAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT COALESCE(criticality, 'None'), COUNT(*)
            FROM issue
            WHERE status IN ('Open', 'Assigned') AND category <> 'SourceFreshness'
            GROUP BY 1
            """,
            connection);
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            counts[reader.GetString(0)] = reader.GetInt64(1);

        return counts;
    }

    public static async Task LockPairAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string instrumentId,
        string path,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@key, @seed))",
            connection,
            transaction);
        command.Parameters.AddWithValue("key", instrumentId + "\n" + path);
        command.Parameters.AddWithValue("seed", 0L);
        await command.ExecuteScalarAsync(cancellationToken);
    }

    private static void AddFilter(
        NpgsqlCommand command,
        List<string> where,
        string column,
        string? value,
        string? parameter = null)
    {
        if (value is null)
            return;

        var name = parameter ?? column;
        where.Add($"{column} = @{name}");
        command.Parameters.AddWithValue(name, value);
    }

    private static async Task<Issue?> ReadSingleAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadIssue(reader) : null;
    }

    private static void Bind(NpgsqlCommand command, Issue issue)
    {
        command.Parameters.AddWithValue("issueId", issue.IssueId);
        command.Parameters.AddWithValue("instrumentId", issue.InstrumentId);
        command.Parameters.AddWithValue("path", issue.Path);
        command.Parameters.AddWithValue("category", issue.Category.ToString());
        command.Parameters.AddWithValue("status", issue.Status.ToString());
        command.Parameters.AddWithValue("criticality", DbValue(issue.Criticality?.ToString()));
        command.Parameters.AddWithValue("instrumentKind", DbValue(issue.InstrumentKind));
        command.Parameters.AddWithValue("reason", issue.Reason);
        command.Parameters.Add(JsonParameter("claims", ClaimsJson(issue.Claims)));
        command.Parameters.AddWithValue("assignee", DbValue(issue.Assignee));
        command.Parameters.AddWithValue("openedAt", issue.OpenedAt);
        command.Parameters.AddWithValue("updatedAt", issue.UpdatedAt);
        command.Parameters.AddWithValue("causeEventId", issue.CauseEventId);
        command.Parameters.AddWithValue("correlationId", DbValue(issue.CorrelationId));
        command.Parameters.AddWithValue("decidedBy", DbValue(issue.DecidedBy));
        command.Parameters.AddWithValue("decision", DbValue(issue.Decision));
        command.Parameters.AddWithValue("winningClaimId", DbValue(issue.WinningClaimId));
        command.Parameters.Add(JsonParameter("decisionValue", issue.DecisionValue?.GetRawText()));
        command.Parameters.AddWithValue("validTo", issue.ValidTo is { } validTo ? validTo : DBNull.Value);
        command.Parameters.AddWithValue("targetInstrumentId", DbValue(issue.TargetInstrumentId));
        command.Parameters.AddWithValue("slaStage", DbValue(issue.SlaStage?.ToString()));
        command.Parameters.AddWithValue("instrumentName", DbValue(issue.InstrumentName));
        command.Parameters.AddWithValue("enrichmentItemId", DbValue(issue.EnrichmentItemId));
        command.Parameters.AddWithValue("canCreateInstrument", issue.CanCreateInstrument);
        command.Parameters.Add(JsonParameter("incoming", issue.Incoming?.GetRawText()));
        command.Parameters.AddWithValue("quarantineId", DbValue(issue.QuarantineId));
        command.Parameters.AddWithValue("decisionReason", DbValue(issue.DecisionReason));
    }

    private static string ClaimsJson(IReadOnlyList<DisputedClaim> claims) =>
        JsonSerializer.Serialize(claims, QualityJson.Options);

    private static NpgsqlParameter JsonParameter(string name, string? json) =>
        new(name, NpgsqlDbType.Jsonb) { Value = json is null ? DBNull.Value : json };

    private static object DbValue(string? value) => value is null ? DBNull.Value : value;

    private static Issue ReadIssue(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            Enum.Parse<DqCategory>(reader.GetString(3)),
            Enum.Parse<IssueStatus>(reader.GetString(4)),
            reader.IsDBNull(5) ? null : Enum.Parse<Criticality>(reader.GetString(5)),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.GetString(7),
            JsonSerializer.Deserialize<DisputedClaim[]>(reader.GetString(8), QualityJson.Options) ?? [],
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.GetFieldValue<DateTimeOffset>(10),
            reader.GetFieldValue<DateTimeOffset>(11),
            reader.GetString(12),
            reader.IsDBNull(13) ? null : reader.GetString(13),
            reader.IsDBNull(14) ? null : reader.GetString(14),
            reader.IsDBNull(15) ? null : reader.GetString(15),
            reader.IsDBNull(16) ? null : reader.GetString(16),
            reader.IsDBNull(17) ? null : ParseJson(reader.GetString(17)),
            reader.IsDBNull(18) ? null : reader.GetFieldValue<DateOnly>(18),
            reader.IsDBNull(19) ? null : reader.GetString(19),
            reader.IsDBNull(20) ? null : Enum.Parse<EscalationStage>(reader.GetString(20)),
            reader.IsDBNull(21) ? null : reader.GetString(21),
            reader.IsDBNull(22) ? null : reader.GetString(22),
            reader.IsDBNull(23) ? null : reader.GetString(23),
            reader.GetBoolean(24),
            reader.IsDBNull(25) ? null : ParseJson(reader.GetString(25)),
            reader.IsDBNull(26) ? null : reader.GetString(26));

    private static IssueEvent ReadEvent(NpgsqlDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetGuid(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetFieldValue<DateTimeOffset>(5));

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
