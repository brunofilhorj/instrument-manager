using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Sources.Inoa;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class MasterCdbAcceptanceTests(PostgresFixture postgres)
{
    private const string RatePath = "fixedIncome.indexPercent";

    [Fact]
    public async Task Published_cdb_holds_110_when_another_source_brings_112_and_reprocess_is_quiet()
    {
        var observedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        var laterAt = observedAt.AddHours(1);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Sample("cdb-cdbr260086u.json")));
        var set = Assert.Single(InoaMapper.Map(document.RootElement, observedAt, DateOnly.FromDateTime(observedAt.DateTime)));
        Assert.Equal(InstrumentKind.CDB, set.Kind);

        var instrumentId = await NewCdbAsync();
        var published = await Apply(
            observedAt,
            Candidate(instrumentId, observedAt, "inoa", "batch-cdb", ClaimsOf(set, rate: 110m)));

        Assert.Equal(EventTypes.InstrumentCreated, published.EventType);
        await using var connection = await OpenAsync();
        Assert.Equal("CDB", await OpenTextAsync(connection, instrumentId, "fixedIncome.type"));
        Assert.Equal("CDI", await OpenTextAsync(connection, instrumentId, "fixedIncome.indexer"));
        Assert.Equal(110m, await OpenDecimalAsync(connection, instrumentId, RatePath));
        Assert.Equal("2026-10-28", await OpenTextAsync(connection, instrumentId, "fixedIncome.issueDate"));
        Assert.Equal("2027-01-29", await OpenTextAsync(connection, instrumentId, "fixedIncome.maturityDate"));
        Assert.Equal(1000m, await OpenDecimalAsync(connection, instrumentId, "fixedIncome.nominalValue"));

        var challenged = await Apply(
            laterAt,
            Candidate(
                instrumentId,
                laterAt,
                "outro",
                "batch-cdb-112",
                [new CandidateClaim(RatePath, JsonSerializer.SerializeToElement(112m), null, null)]));

        Assert.False(challenged.Published);
        Assert.Equal(110m, await OpenDecimalAsync(connection, instrumentId, RatePath));
        // Só a taxa diverge. O indexador fica retido com ela, mas não abre conflito próprio.
        // O conflito leva o nome do instrumento, que a fila de curadoria mostra.
        Assert.Equal(1, await CountAsync(
            connection,
            "SELECT count(*) FROM outbox WHERE subject = @subject AND type = @type AND payload->>'InstrumentName' <> ''",
            instrumentId,
            EventTypes.DqConflictDetected));
        Assert.Equal(0, await CountAsync(
            connection,
            "SELECT count(*) FROM outbox WHERE subject = @subject AND type = @type",
            instrumentId,
            EventTypes.InstrumentUpdated));

        var resolved = await CountAsync(
            connection,
            "SELECT count(*) FROM resolved_field WHERE instrument_id = @instrument_id",
            instrumentId,
            null);
        var events = await CountAsync(
            connection,
            "SELECT count(*) FROM outbox WHERE subject = @subject",
            instrumentId,
            null);

        var replay = await Apply(
            laterAt.AddMinutes(1),
            Candidate(
                instrumentId,
                laterAt,
                "outro",
                "batch-cdb-112",
                [new CandidateClaim(RatePath, JsonSerializer.SerializeToElement(112m), null, null)]));

        Assert.False(replay.Published);
        Assert.Equal(resolved, await CountAsync(
            connection,
            "SELECT count(*) FROM resolved_field WHERE instrument_id = @instrument_id",
            instrumentId,
            null));
        Assert.Equal(events, await CountAsync(
            connection,
            "SELECT count(*) FROM outbox WHERE subject = @subject",
            instrumentId,
            null));
        Assert.Equal(110m, await OpenDecimalAsync(connection, instrumentId, RatePath));
    }

    private static IReadOnlyList<CandidateClaim> ClaimsOf(InstrumentManager.Sources.InstrumentClaimSet set, decimal rate) =>
        set.Claims
            .Select(claim => new CandidateClaim(
                claim.Path,
                claim.Path == RatePath ? JsonSerializer.SerializeToElement(rate) : claim.Value.Clone(),
                claim.ValidFrom,
                claim.Confidence))
            .ToArray();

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

    private async Task<Guid> NewCdbAsync()
    {
        await IdentitySchema.ApplyAsync(postgres.ConnectionString);
        await MasterSchema.ApplyAsync(postgres.ConnectionString);
        await using var connection = await OpenAsync();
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

    private static EventEnvelope<InstrumentCandidate> Candidate(
        Guid instrumentId,
        DateTimeOffset observedAt,
        string sourceId,
        string batchId,
        IReadOnlyList<CandidateClaim> claims) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.InstrumentCandidate,
            1,
            instrumentId.ToString(),
            observedAt,
            batchId,
            null,
            new InstrumentCandidate(instrumentId.ToString(), sourceId, observedAt, 1, claims, []));

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<string> OpenTextAsync(NpgsqlConnection connection, Guid instrumentId, string path)
    {
        var json = await OpenJsonAsync(connection, instrumentId, path);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetString() ?? throw new InvalidOperationException($"Campo {path} sem texto.");
    }

    private static async Task<decimal> OpenDecimalAsync(NpgsqlConnection connection, Guid instrumentId, string path)
    {
        var json = await OpenJsonAsync(connection, instrumentId, path);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetDecimal();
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
        var scalar = await command.ExecuteScalarAsync();
        return scalar as string ?? throw new InvalidOperationException($"Campo {path} ausente.");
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
