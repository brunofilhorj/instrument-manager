using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Persistence;
using InstrumentManager.Quality.Shadow;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Critério 5.6: conflito de identidade vira issue, a curadoria escolhe o instrumento e a próxima ingestão
/// resolve para ele. Nada é mesclado sem essa decisão.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class IdentityDecisionTests(PostgresFixture postgres) : IAsyncLifetime
{
    private string _connectionString = string.Empty;

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Assigned_identity_conflict_resolves_to_the_chosen_instrument_on_the_next_ingestion()
    {
        var observedAt = new DateTimeOffset(2026, 12, 20, 15, 0, 0, TimeSpan.Zero);
        var decidedAt = observedAt.AddHours(1);
        await IdentitySchema.ApplyAsync(_connectionString);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await QualitySchema.ApplyAsync(dataSource);

        var cache = new InMemoryAliasCache();
        var resolver = new IdentityResolver(dataSource, cache, new FixedTime(observedAt));
        var cetip = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(Cdb("CDB-DECISAO")));
        var b3 = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(Line("OUTRO3", "SEC-DECISAO")));

        var clashRequest = Clash();
        var clash = Assert.IsType<IdentityDecision.Quarantined>(await resolver.ResolveAsync(clashRequest));
        Assert.Contains(cetip.InstrumentId, clash.InstrumentIds);
        Assert.Contains(b3.InstrumentId, clash.InstrumentIds);

        await using var connection = await OpenAsync();
        var conflict = await ConflictAsync(connection);
        var clock = new FixedTime(decidedAt);
        var issues = new IssueStore(dataSource, clock);
        var handler = new DqEventHandler(issues, new ShadowReportStore(dataSource, clock), new ConsumedEventStore(dataSource, clock));
        await handler.HandleAsync(
            new EventEnvelope<object>(
                "conflict-" + clash.QuarantineId.ToString("N"),
                EventTypes.DqConflictDetected,
                2,
                conflict.InstrumentId,
                observedAt,
                null,
                null,
                conflict),
            CancellationToken.None);

        var issue = Assert.Single(await issues.ListAsync(
            new IssueFilter(null, DqCategory.Identity, null, conflict.InstrumentId, DqConflictDetected.IdentityPath, null),
            CancellationToken.None));
        Assert.Equal(IssueError.NotAssignedCode, (await issues.DecideAsync(
            issue.IssueId,
            new CurationChoice("bruno", null, null, null, cetip.InstrumentId.ToString()),
            CancellationToken.None)).Error!.Code);
        Assert.True((await issues.AssignAsync(issue.IssueId, "bruno", "bruno", CancellationToken.None)).IsSuccess);
        Assert.False((await issues.DecideAsync(
            issue.IssueId,
            new CurationChoice("bruno", null, null, null, null, DqResolved.CreateInstrument),
            CancellationToken.None)).IsSuccess);
        var decided = await issues.DecideAsync(
            issue.IssueId,
            new CurationChoice("bruno", null, null, null, cetip.InstrumentId.ToString()),
            CancellationToken.None);
        Assert.True(decided.IsSuccess);

        var resolved = await ResolvedAsync(connection, conflict.InstrumentId);
        Assert.Equal(DqCategory.Identity, resolved.Resolved.Category);
        Assert.Equal(cetip.InstrumentId.ToString(), resolved.Resolved.TargetInstrumentId);
        Assert.Equal(issue.IssueId.ToString(), resolved.Resolved.IssueId);

        var applier = new IdentityDecisionApplier(dataSource, cache, clock);
        await applier.ApplyAsync(resolved.Envelope);
        await applier.ApplyAsync(resolved.Envelope);

        Assert.Equal(cetip.InstrumentId, await OwnerAsync(connection, IdentifierType.CETIP_CODE, "CDB-DECISAO"));
        Assert.Equal(cetip.InstrumentId, await OwnerAsync(connection, IdentifierType.B3_SECURITY_ID, "SEC-DECISAO"));
        Assert.Equal(2, await CountAsync(connection, "SELECT COUNT(*) FROM instrument"));
        Assert.Equal(issue.IssueId.ToString(), await ScalarAsync(
            connection,
            "SELECT issue_id FROM quarantine WHERE quarantine_id = @id",
            ("id", clash.QuarantineId)));
        Assert.Equal("AssignInstrument", await ScalarAsync(
            connection,
            "SELECT decision FROM quarantine WHERE quarantine_id = @id",
            ("id", clash.QuarantineId)));
        Assert.NotNull(await ScalarAsync(
            connection,
            "SELECT resolved_at FROM quarantine WHERE quarantine_id = @id",
            ("id", clash.QuarantineId)));

        var again = Assert.IsType<IdentityDecision.Resolved>(await resolver.ResolveAsync(clashRequest));
        Assert.Equal(cetip.InstrumentId, again.InstrumentId);
        Assert.False(again.Created);
        Assert.Equal(2, await CountAsync(connection, "SELECT COUNT(*) FROM instrument"));
        Assert.Equal(0, await CountAsync(
            connection,
            "SELECT COUNT(*) FROM quarantine WHERE resolved_at IS NULL"));
    }

    [Fact]
    public async Task Dismissed_identity_conflict_closes_the_quarantine_without_moving_aliases()
    {
        var observedAt = new DateTimeOffset(2026, 12, 20, 16, 0, 0, TimeSpan.Zero);
        await IdentitySchema.ApplyAsync(_connectionString);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await QualitySchema.ApplyAsync(dataSource);

        var cache = new InMemoryAliasCache();
        var resolver = new IdentityResolver(dataSource, cache, new FixedTime(observedAt));
        var cetip = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(Cdb("CDB-DESCARTE")));
        var b3 = Assert.IsType<IdentityDecision.Resolved>(
            await resolver.ResolveAsync(Line("DESC3", "SEC-DESCARTE")));
        var clash = Assert.IsType<IdentityDecision.Quarantined>(await resolver.ResolveAsync(Clash("CDB-DESCARTE", "SEC-DESCARTE", "DESC3")));

        await using var connection = await OpenAsync();
        var conflict = await ConflictAsync(connection);
        var clock = new FixedTime(observedAt.AddHours(1));
        var issues = new IssueStore(dataSource, clock);
        var handler = new DqEventHandler(issues, new ShadowReportStore(dataSource, clock), new ConsumedEventStore(dataSource, clock));
        await handler.HandleAsync(
            new EventEnvelope<object>(
                "conflict-" + clash.QuarantineId.ToString("N"),
                EventTypes.DqConflictDetected,
                2,
                conflict.InstrumentId,
                observedAt,
                null,
                null,
                conflict),
            CancellationToken.None);

        var issue = Assert.Single(await issues.ListAsync(
            new IssueFilter(null, DqCategory.Identity, null, conflict.InstrumentId, DqConflictDetected.IdentityPath, null),
            CancellationToken.None));
        Assert.True((await issues.AssignAsync(issue.IssueId, "bruno", "bruno", CancellationToken.None)).IsSuccess);
        Assert.True((await issues.DismissAsync(issue.IssueId, "bruno", CancellationToken.None)).IsSuccess);

        var resolved = await ResolvedAsync(connection, conflict.InstrumentId);
        Assert.Equal("Dismiss", resolved.Resolved.Decision);
        Assert.Null(resolved.Resolved.TargetInstrumentId);

        await new IdentityDecisionApplier(dataSource, cache, clock).ApplyAsync(resolved.Envelope);

        Assert.Equal(cetip.InstrumentId, await OwnerAsync(connection, IdentifierType.CETIP_CODE, "CDB-DESCARTE"));
        Assert.Equal(b3.InstrumentId, await OwnerAsync(connection, IdentifierType.B3_SECURITY_ID, "SEC-DESCARTE"));
        Assert.Equal(issue.IssueId.ToString(), await ScalarAsync(
            connection,
            "SELECT issue_id FROM quarantine WHERE quarantine_id = @id",
            ("id", clash.QuarantineId)));
        Assert.IsType<IdentityDecision.Quarantined>(
            await resolver.ResolveAsync(Clash("CDB-DESCARTE", "SEC-DESCARTE", "DESC3")));
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static IdentityRequest Cdb(string cetip) => new(
        InstrumentKind.CDB,
        cetip,
        "BRL",
        "CDB",
        null,
        null,
        null,
        null,
        [Id(IdentifierType.CETIP_CODE, cetip)]);

    private static IdentityRequest Line(string ticker, string securityId) => new(
        InstrumentKind.Equity,
        ticker,
        "BRL",
        null,
        null,
        null,
        null,
        null,
        [
            Id(IdentifierType.B3_SECURITY_ID, securityId),
            Id(IdentifierType.TICKER, ticker),
        ]);

    private static IdentityRequest Clash(
        string cetip = "CDB-DECISAO",
        string securityId = "SEC-DECISAO",
        string ticker = "OUTRO3") => new(
        InstrumentKind.Equity,
        "Conflito",
        "BRL",
        null,
        null,
        null,
        null,
        null,
        [
            Id(IdentifierType.CETIP_CODE, cetip),
            Id(IdentifierType.B3_SECURITY_ID, securityId),
            Id(IdentifierType.TICKER, ticker),
        ]);

    private static NormalizedIdentifier Id(IdentifierType type, string value) =>
        new(type, value, "inoa", null, null, null);

    private static async Task<DqConflictDetected> ConflictAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(
            "SELECT payload::text FROM normalizer_outbox WHERE type = @type ORDER BY occurred_at DESC LIMIT 1",
            connection);
        command.Parameters.AddWithValue("type", EventTypes.DqConflictDetected);
        var payload = (string)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Conflito de identidade ausente."));
        return JsonSerializer.Deserialize<DqConflictDetected>(payload)
            ?? throw new InvalidOperationException("Payload de conflito vazio.");
    }

    private static async Task<(EventEnvelope<DqResolved> Envelope, DqResolved Resolved)> ResolvedAsync(
        NpgsqlConnection connection,
        string subject)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT event_id, occurred_at, payload::text
            FROM quality_outbox
            WHERE subject = @subject
            """,
            connection);
        command.Parameters.AddWithValue("subject", subject);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var resolved = JsonSerializer.Deserialize<DqResolved>(reader.GetString(2))
            ?? throw new InvalidOperationException("dq.resolved sem payload.");
        var envelope = new EventEnvelope<DqResolved>(
            reader.GetString(0),
            EventTypes.DqResolved,
            2,
            subject,
            reader.GetFieldValue<DateTimeOffset>(1),
            null,
            null,
            resolved);
        return (envelope, resolved);
    }

    private static async Task<Guid> OwnerAsync(NpgsqlConnection connection, IdentifierType type, string value)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT instrument_id
            FROM instrument_aliases
            WHERE id_type = @id_type AND id_value = @id_value AND valid_to IS NULL
            """,
            connection);
        command.Parameters.AddWithValue("id_type", type.ToString());
        command.Parameters.AddWithValue("id_value", value);
        var scalar = await command.ExecuteScalarAsync();
        return Assert.IsType<Guid>(scalar);
    }

    private static async Task<object?> ScalarAsync(
        NpgsqlConnection connection,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return await command.ExecuteScalarAsync();
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        var scalar = await command.ExecuteScalarAsync();
        return Convert.ToInt64(scalar);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
