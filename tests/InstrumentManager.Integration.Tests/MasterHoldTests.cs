using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class MasterHoldTests(PostgresFixture postgres)
{
    [Fact]
    public async Task New_instrument_with_critical_conflict_stays_pending_and_is_not_published()
    {
        var instrumentId = await NewInstrumentAsync();
        var observedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        var candidate = Candidate(
            instrumentId,
            observedAt,
            "inoa",
            ("identifiers.ISIN", "BRENERACNOR1"),
            ("identifiers.ISIN", "BRENERACNOR2"));

        var result = await Apply(observedAt, candidate);
        var again = await Apply(observedAt, candidate);

        Assert.False(result.Published);
        Assert.False(again.Published);
        await using var connection = await OpenAsync();
        Assert.Equal(nameof(InstrumentStatus.Pending), await StatusAsync(connection, instrumentId));
        Assert.Equal(0, await CountAsync(connection, "SELECT count(*) FROM outbox WHERE subject = @subject AND type = @type", instrumentId, EventTypes.InstrumentCreated));
        Assert.Equal(1, await CountAsync(connection, "SELECT count(*) FROM outbox WHERE subject = @subject AND type = @type", instrumentId, EventTypes.DqConflictDetected));
        var conflict = await ConflictAsync(connection, instrumentId);
        Assert.Equal(DqCategory.Field, conflict.Category);
        Assert.Equal(Criticality.Critical, conflict.Criticality);
        Assert.Equal(nameof(InstrumentKind.Equity), conflict.InstrumentKind);
        Assert.Equal("identifiers.ISIN", conflict.Path);
        Assert.False(string.IsNullOrWhiteSpace(conflict.InstrumentName));
        Assert.Equal(1, await SchemaVersionAsync(connection, instrumentId, EventTypes.DqConflictDetected));
        Assert.Equal(0, await CountAsync(connection, "SELECT count(*) FROM resolved_field WHERE instrument_id = @instrument_id", instrumentId, null));
    }

    [Fact]
    public async Task Held_group_keeps_the_current_values_and_opens_a_conflict()
    {
        var instrumentId = await NewInstrumentAsync();
        var firstAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        var laterAt = firstAt.AddMinutes(10);
        await Apply(firstAt, Candidate(instrumentId, firstAt, "inoa", ("equity.lotSize", 100m), ("equity.tickSize", 1m)));

        var result = await Apply(laterAt, Candidate(instrumentId, laterAt, "inoa", ("equity.lotSize", 200m), ("equity.tickSize", 2m)));

        Assert.False(result.Published);
        await using var connection = await OpenAsync();
        Assert.Equal("100", await OpenValueAsync(connection, instrumentId, "equity.lotSize"));
        Assert.Equal("1", await OpenValueAsync(connection, instrumentId, "equity.tickSize"));
        Assert.Equal(0, await CountAsync(connection, "SELECT count(*) FROM outbox WHERE subject = @subject AND type = @type", instrumentId, EventTypes.InstrumentUpdated));
        Assert.True(await CountAsync(connection, "SELECT count(*) FROM outbox WHERE subject = @subject AND type = @type", instrumentId, EventTypes.DqConflictDetected) >= 1);
    }

    private async Task<CandidateApplyResult> Apply(DateTimeOffset now, EventEnvelope<InstrumentCandidate> candidate)
    {
        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        var applier = new CandidateApplier(
            dataSource,
            new SurvivorshipEngine(),
            RegistryConfigs.SeedFieldPolicy,
            new InstrumentReadProjector(),
            new InstrumentStateReader(),
            new FixedTime(now));
        return await applier.ApplyAsync(candidate, CancellationToken.None);
    }

    private async Task<Guid> NewInstrumentAsync()
    {
        await IdentitySchema.ApplyAsync(postgres.ConnectionString);
        await MasterSchema.ApplyAsync(postgres.ConnectionString);
        await using var connection = await OpenAsync();
        var securityId = Guid.CreateVersion7();
        var instrumentId = Guid.CreateVersion7();
        var issuerId = Guid.CreateVersion7();

        await using var security = new NpgsqlCommand(
            """
            INSERT INTO security (security_id, isin, share_class, issuer_id)
            VALUES (@security_id, NULL, 'ON', @issuer_id)
            """,
            connection);
        security.Parameters.AddWithValue("security_id", securityId);
        security.Parameters.AddWithValue("issuer_id", issuerId);
        await security.ExecuteNonQueryAsync();

        await using var instrument = new NpgsqlCommand(
            """
            INSERT INTO instrument (
                instrument_id, kind, subtype, status, name, currency, security_id, issuer_id)
            VALUES (
                @instrument_id, 'Equity', NULL, 'Active', 'Eletrobras', 'BRL', @security_id, @issuer_id)
            """,
            connection);
        instrument.Parameters.AddWithValue("instrument_id", instrumentId);
        instrument.Parameters.AddWithValue("security_id", securityId);
        instrument.Parameters.AddWithValue("issuer_id", issuerId);
        await instrument.ExecuteNonQueryAsync();
        return instrumentId;
    }

    private static EventEnvelope<InstrumentCandidate> Candidate(
        Guid instrumentId,
        DateTimeOffset observedAt,
        string sourceId,
        params (string Path, object Value)[] claims) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.InstrumentCandidate,
            1,
            instrumentId.ToString(),
            observedAt,
            "batch-hold",
            null,
            new InstrumentCandidate(
                instrumentId.ToString(),
                sourceId,
                observedAt,
                1,
                claims.Select(claim => new CandidateClaim(claim.Path, JsonSerializer.SerializeToElement(claim.Value), null, null)).ToArray(),
                []));

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<string> StatusAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT status FROM instrument WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return (string)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Instrumento ausente."));
    }

    private static async Task<string> OpenValueAsync(NpgsqlConnection connection, Guid instrumentId, string path)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT value::text
            FROM resolved_field
            WHERE instrument_id = @instrument_id AND path = @path AND valid_to IS NULL
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("path", path);
        return (string)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException($"Campo {path} ausente."));
    }

    private static async Task<int> CountAsync(NpgsqlConnection connection, string sql, Guid instrumentId, string? type)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        if (sql.Contains("@subject", StringComparison.Ordinal))
            command.Parameters.AddWithValue("subject", instrumentId.ToString());
        else
            command.Parameters.AddWithValue("instrument_id", instrumentId);
        if (type is not null)
            command.Parameters.AddWithValue("type", type);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<DqConflictDetected> ConflictAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT payload::text
            FROM outbox
            WHERE subject = @subject AND type = @type
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue("type", EventTypes.DqConflictDetected);
        var payload = (string)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Conflito ausente."));
        return JsonSerializer.Deserialize<DqConflictDetected>(payload)
            ?? throw new InvalidOperationException("Payload de conflito vazio.");
    }

    private static async Task<int> SchemaVersionAsync(NpgsqlConnection connection, Guid instrumentId, string type)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT schema_version
            FROM outbox
            WHERE subject = @subject AND type = @type
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue("type", type);
        return (int)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Conflito ausente."));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
