using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Persistence;
using InstrumentManager.Quality.Shadow;
using InstrumentManager.Sources.Inoa;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Critério 5.8 (primeiro item) e 5.7: CDB novo em conflito fica Pending, a curadoria escolhe 110% e o cadastro
/// publica com o claim da curadoria. Vencida a validade, o campo volta ao cálculo.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class CurationDecisionTests(PostgresFixture postgres)
{
    private const string RatePath = "fixedIncome.indexPercent";

    [Fact]
    public async Task Pending_cdb_is_published_when_curation_chooses_110_and_returns_to_calculation_after_validity()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        var observedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        var decidedAt = observedAt.AddHours(2);
        var validTo = new DateOnly(2027, 6, 30);
        var expiredAt = new DateTimeOffset(2027, 7, 1, 0, 0, 0, TimeSpan.Zero);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Sample("cdb-cdbr260086u.json")));
        var set = Assert.Single(InoaMapper.Map(document.RootElement, observedAt, DateOnly.FromDateTime(observedAt.DateTime)));
        var instrumentId = await NewCdbAsync(connectionString);
        await InsertClaimAsync(connectionString, instrumentId, RatePath, 112m, "outro", observedAt);

        var pending = await ApplyAsync(connectionString, observedAt, Candidate(instrumentId, observedAt, ClaimsOf(set, 110m)));
        Assert.False(pending.Published);

        await using var connection = await OpenAsync(connectionString);
        Assert.Equal(nameof(InstrumentStatus.Pending), await StatusAsync(connection, instrumentId));
        Assert.Equal(0, await CountAsync(connection, instrumentId, EventTypes.InstrumentCreated));

        var conflict = await RateConflictAsync(connection, instrumentId);
        var chosen = Assert.Single(conflict.Claims, claim => claim.Value.GetDecimal() == 110m);
        await using var quality = NpgsqlDataSource.Create(connectionString);
        await QualitySchema.ApplyAsync(quality);
        var clock = new FixedTime(decidedAt);
        var issues = new IssueStore(quality, clock);
        var handler = new DqEventHandler(issues, new ShadowReportStore(quality, clock), new ConsumedEventStore(quality, clock));
        await handler.HandleAsync(
            new EventEnvelope<object>(
                "conflict-" + instrumentId.ToString("N"),
                EventTypes.DqConflictDetected,
                1,
                instrumentId.ToString(),
                observedAt,
                null,
                null,
                conflict),
            CancellationToken.None);

        var issue = Assert.Single(await issues.ListAsync(
            new IssueFilter(null, DqCategory.Field, null, instrumentId.ToString(), RatePath, null),
            CancellationToken.None));
        var decided = await issues.DecideAsync(
            issue.IssueId,
            new CurationChoice("bruno", chosen.ClaimId, null, validTo, null),
            CancellationToken.None);
        Assert.True(decided.IsSuccess);

        var resolved = await ResolvedAsync(connection, instrumentId);
        var published = await ApplyResolvedAsync(connectionString, decidedAt, resolved.Envelope);
        Assert.Equal(EventTypes.InstrumentCreated, published.EventType);
        Assert.Equal(110m, await OpenDecimalAsync(connection, instrumentId, RatePath));
        Assert.Equal(KnownSources.Curatorship, await WinningSourceAsync(connection, instrumentId, RatePath));
        Assert.NotEqual(nameof(InstrumentStatus.Pending), await StatusAsync(connection, instrumentId));
        Assert.Equal(1, await CountAsync(connection, instrumentId, EventTypes.InstrumentCreated));
        Assert.Equal(1, await CountAsync(connection, instrumentId, EventTypes.InstrumentState));
        Assert.False((await StateAsync(connection, instrumentId)).IsPending);

        var replay = await ApplyResolvedAsync(connectionString, decidedAt, resolved.Envelope);
        Assert.False(replay.Published);
        Assert.Equal(1, await CountAsync(connection, instrumentId, EventTypes.InstrumentCreated));

        var conflictsBefore = await CountAsync(connection, instrumentId, EventTypes.DqConflictDetected);
        var changed = await ExpireAsync(connectionString, expiredAt);
        Assert.True(changed >= 1);
        Assert.Equal(110m, await OpenDecimalAsync(connection, instrumentId, RatePath));
        Assert.Equal(0, await CountAsync(connection, instrumentId, EventTypes.InstrumentUpdated));
        Assert.Contains(RatePath, await HeldPathsAsync(connection, instrumentId));
        Assert.True(await CountAsync(connection, instrumentId, EventTypes.DqConflictDetected) > conflictsBefore);

        var conflictsAfter = await CountAsync(connection, instrumentId, EventTypes.DqConflictDetected);
        Assert.Equal(0, await ExpireAsync(connectionString, expiredAt.AddHours(1)));
        Assert.Equal(conflictsAfter, await CountAsync(connection, instrumentId, EventTypes.DqConflictDetected));
    }

    [Fact]
    public async Task Expired_override_emits_an_update_when_the_value_changes()
    {
        const string namePath = "name";
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        var observedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        var decidedAt = observedAt.AddHours(1);
        var expiredAt = new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Sample("cdb-cdbr260086u.json")));
        var set = Assert.Single(InoaMapper.Map(document.RootElement, observedAt, DateOnly.FromDateTime(observedAt.DateTime)));
        var instrumentId = await NewCdbAsync(connectionString);
        var created = await ApplyAsync(connectionString, observedAt, Candidate(instrumentId, observedAt, ClaimsOf(set, 110m)));
        Assert.Equal(EventTypes.InstrumentCreated, created.EventType);

        await using var connection = await OpenAsync(connectionString);
        var originalName = await OpenTextAsync(connection, instrumentId, namePath);
        var resolved = new EventEnvelope<DqResolved>(
            "resolved-" + instrumentId.ToString("N"),
            EventTypes.DqResolved,
            1,
            instrumentId.ToString(),
            decidedAt,
            null,
            null,
            new DqResolved(
                instrumentId.ToString(),
                namePath,
                "InformValue",
                "",
                "bruno",
                DqCategory.Field,
                Guid.CreateVersion7().ToString(),
                JsonSerializer.SerializeToElement("CDB curado"),
                new DateOnly(2027, 1, 1),
                null));
        var overridden = await ApplyResolvedAsync(connectionString, decidedAt, resolved);
        Assert.Equal(EventTypes.InstrumentUpdated, overridden.EventType);
        Assert.Equal("CDB curado", await OpenTextAsync(connection, instrumentId, namePath));
        Assert.Equal(ResolutionOutcome.Manual, await LastOutcomeAsync(connection, instrumentId, namePath));

        Assert.True(await ExpireAsync(connectionString, expiredAt) >= 1);
        Assert.Equal(originalName, await OpenTextAsync(connection, instrumentId, namePath));
        Assert.Equal("inoa", await WinningSourceAsync(connection, instrumentId, namePath));
        Assert.Equal(2, await CountAsync(connection, instrumentId, EventTypes.InstrumentUpdated));
        Assert.Equal(ResolutionOutcome.Resolved, await LastOutcomeAsync(connection, instrumentId, namePath));
    }

    private static async Task<CandidateApplyResult> ApplyAsync(
        string connectionString,
        DateTimeOffset now,
        EventEnvelope<InstrumentCandidate> candidate)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        return await Applier(dataSource, now).ApplyAsync(candidate, CancellationToken.None);
    }

    private static async Task<CandidateApplyResult> ApplyResolvedAsync(
        string connectionString,
        DateTimeOffset now,
        EventEnvelope<DqResolved> resolved)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        return await Applier(dataSource, now).ApplyResolvedAsync(resolved, CancellationToken.None);
    }

    private static async Task<int> ExpireAsync(string connectionString, DateTimeOffset now)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        return await Applier(dataSource, now).ExpireCuratorshipAsync(CancellationToken.None);
    }

    private static CandidateApplier Applier(NpgsqlDataSource dataSource, DateTimeOffset now) =>
        new(
            dataSource,
            new SurvivorshipEngine(),
            RegistryConfigs.SeedFieldPolicy,
            new InstrumentReadProjector(),
            new InstrumentStateReader(),
            new FixedTime(now));

    private static async Task<Guid> NewCdbAsync(string connectionString)
    {
        await IdentitySchema.ApplyAsync(connectionString);
        await MasterSchema.ApplyAsync(connectionString);
        await using var connection = await OpenAsync(connectionString);
        var instrumentId = Guid.CreateVersion7();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO instrument (instrument_id, kind, subtype, status, name, currency)
            VALUES (@instrument_id, 'CDB', NULL, 'Active', 'CDBR260086U', 'BRL')
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await command.ExecuteNonQueryAsync();
        return instrumentId;
    }

    private static async Task InsertClaimAsync(
        string connectionString,
        Guid instrumentId,
        string path,
        decimal value,
        string sourceId,
        DateTimeOffset observedAt)
    {
        await using var connection = await OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO claim (
                claim_id, instrument_id, path, value, source_id,
                observed_at, recorded_at, confidence, mode)
            VALUES (
                @claim_id, @instrument_id, @path, @value, @source_id,
                @observed_at, @recorded_at, 1, 'Active')
            """,
            connection);
        command.Parameters.AddWithValue("claim_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("path", path);
        command.Parameters.Add(new NpgsqlParameter("value", NpgsqlTypes.NpgsqlDbType.Jsonb)
        {
            Value = JsonSerializer.Serialize(value),
        });
        command.Parameters.AddWithValue("source_id", sourceId);
        command.Parameters.AddWithValue("observed_at", observedAt);
        command.Parameters.AddWithValue("recorded_at", observedAt);
        await command.ExecuteNonQueryAsync();
    }

    private static IReadOnlyList<CandidateClaim> ClaimsOf(InstrumentManager.Sources.InstrumentClaimSet set, decimal rate) =>
        set.Claims
            .Select(claim => new CandidateClaim(
                claim.Path,
                claim.Path == RatePath ? JsonSerializer.SerializeToElement(rate) : claim.Value.Clone(),
                claim.ValidFrom,
                claim.Confidence))
            .ToArray();

    private static EventEnvelope<InstrumentCandidate> Candidate(
        Guid instrumentId,
        DateTimeOffset observedAt,
        IReadOnlyList<CandidateClaim> claims) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.InstrumentCandidate,
            1,
            instrumentId.ToString(),
            observedAt,
            "batch-cdb",
            null,
            new InstrumentCandidate(instrumentId.ToString(), "inoa", observedAt, 1, claims, []));

    private static async Task<DqConflictDetected> RateConflictAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT payload::text
            FROM outbox
            WHERE subject = @subject AND type = @type
            ORDER BY occurred_at, event_id
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue("type", EventTypes.DqConflictDetected);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var conflict = JsonSerializer.Deserialize<DqConflictDetected>(reader.GetString(0))
                ?? throw new InvalidOperationException("Conflito sem payload.");
            if (conflict.Path == RatePath)
                return conflict;
        }

        throw new InvalidOperationException("Conflito da taxa não foi emitido.");
    }

    private static async Task<(EventEnvelope<DqResolved> Envelope, DqResolved Resolved)> ResolvedAsync(
        NpgsqlConnection connection,
        Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT event_id, occurred_at, payload::text
            FROM quality_outbox
            WHERE subject = @subject
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var resolved = JsonSerializer.Deserialize<DqResolved>(reader.GetString(2))
            ?? throw new InvalidOperationException("dq.resolved sem payload.");
        var envelope = new EventEnvelope<DqResolved>(
            reader.GetString(0),
            EventTypes.DqResolved,
            1,
            instrumentId.ToString(),
            reader.GetFieldValue<DateTimeOffset>(1),
            null,
            null,
            resolved);
        return (envelope, resolved);
    }

    private static async Task<InstrumentState> StateAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT payload::text
            FROM outbox
            WHERE subject = @subject AND type = @type
            ORDER BY occurred_at DESC, event_id DESC
            LIMIT 1
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue("type", EventTypes.InstrumentState);
        var json = (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("State ausente.");
        return JsonSerializer.Deserialize<InstrumentState>(json)
            ?? throw new InvalidOperationException("State sem payload.");
    }

    private static async Task<ResolutionOutcome> LastOutcomeAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        string path)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT payload::text
            FROM outbox
            WHERE subject = @subject AND type = @type
            ORDER BY occurred_at DESC, event_id DESC
            LIMIT 1
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue("type", EventTypes.InstrumentUpdated);
        var json = (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Atualização ausente.");
        var updated = JsonSerializer.Deserialize<InstrumentUpdated>(json)
            ?? throw new InvalidOperationException("Atualização sem payload.");
        return Assert.Single(updated.Changes, change => change.Path == path).Outcome;
    }

    private static async Task<string> WinningSourceAsync(NpgsqlConnection connection, Guid instrumentId, string path)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT claim.source_id
            FROM resolved_field
            JOIN claim ON claim.claim_id = resolved_field.winning_claim_id
            WHERE resolved_field.instrument_id = @instrument_id
              AND resolved_field.path = @path
              AND resolved_field.valid_to IS NULL
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("path", path);
        return (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException($"Campo {path} sem claim vencedor.");
    }

    private static async Task<string[]> HeldPathsAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT held_paths FROM instrument_read WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return await command.ExecuteScalarAsync() as string[] ?? [];
    }

    private static async Task<string> StatusAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT status FROM instrument WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Instrumento ausente.");
    }

    private static async Task<decimal> OpenDecimalAsync(NpgsqlConnection connection, Guid instrumentId, string path)
    {
        using var document = JsonDocument.Parse(await OpenJsonAsync(connection, instrumentId, path));
        return document.RootElement.GetDecimal();
    }

    private static async Task<string> OpenTextAsync(NpgsqlConnection connection, Guid instrumentId, string path)
    {
        using var document = JsonDocument.Parse(await OpenJsonAsync(connection, instrumentId, path));
        return document.RootElement.GetString()
            ?? throw new InvalidOperationException($"Campo {path} sem texto.");
    }

    private static async Task<string> OpenJsonAsync(NpgsqlConnection connection, Guid instrumentId, string path)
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
        return (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException($"Campo {path} ausente.");
    }

    private static async Task<int> CountAsync(NpgsqlConnection connection, Guid instrumentId, string type)
    {
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM outbox WHERE subject = @subject AND type = @type",
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue("type", type);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static string Sample(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Amostra {fileName} não encontrada a partir de {AppContext.BaseDirectory}.");
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
