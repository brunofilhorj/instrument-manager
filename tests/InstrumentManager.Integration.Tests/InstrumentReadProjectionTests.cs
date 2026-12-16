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
public sealed class InstrumentReadProjectionTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset FirstAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Published_instrument_is_projected_with_fields_aliases_and_version()
    {
        var instrumentId = await NewEquityAsync(ticker: "PROJ3");

        await Applier(FirstAt).ApplyAsync(
            Candidate(instrumentId, FirstAt, ("name", "Projecao SA"), ("equity.lotSize", 100m)),
            CancellationToken.None);

        await using var connection = await OpenAsync();
        var header = await HeaderAsync(connection, instrumentId);
        Assert.Equal(nameof(InstrumentStatus.Active), header.Status);
        Assert.Equal(1, header.Version);
        Assert.Empty(header.HeldPaths);
        Assert.Equal(
            await CountAsync(connection, "resolved_field", instrumentId),
            await CountAsync(connection, "instrument_read_field", instrumentId));
        Assert.Equal(1, await CountAsync(connection, "instrument_read_alias", instrumentId));
    }

    [Fact]
    public async Task Held_field_is_marked_and_keeps_the_published_version()
    {
        var instrumentId = await NewEquityAsync(ticker: "HELD3");
        var laterAt = FirstAt.AddMinutes(10);
        await Applier(FirstAt).ApplyAsync(
            Candidate(instrumentId, FirstAt, ("equity.lotSize", 100m), ("equity.tickSize", 1m)),
            CancellationToken.None);

        await Applier(laterAt).ApplyAsync(
            Candidate(instrumentId, laterAt, ("equity.lotSize", 200m), ("equity.tickSize", 2m)),
            CancellationToken.None);

        await using var connection = await OpenAsync();
        var header = await HeaderAsync(connection, instrumentId);
        Assert.Equal(1, header.Version);
        Assert.Contains("equity.lotSize", header.HeldPaths);
        Assert.Contains("equity.tickSize", header.HeldPaths);
    }

    [Fact]
    public async Task Pending_instrument_is_projected_as_pending_without_a_published_version()
    {
        var instrumentId = await NewEquityAsync(ticker: "PEND3");

        await Applier(FirstAt).ApplyAsync(
            Candidate(instrumentId, FirstAt, ("identifiers.ISIN", "BRPENDACNOR1"), ("identifiers.ISIN", "BRPENDACNOR2")),
            CancellationToken.None);

        await using var connection = await OpenAsync();
        var header = await HeaderAsync(connection, instrumentId);
        Assert.Equal(nameof(InstrumentStatus.Pending), header.Status);
        Assert.Equal(0, header.Version);
    }

    private CandidateApplier Applier(DateTimeOffset now) =>
        new(
            NpgsqlDataSource.Create(postgres.ConnectionString),
            new SurvivorshipEngine(),
            SeededFieldPolicy.Load(),
            new InstrumentReadProjector(),
            new FixedTime(now));

    private async Task<Guid> NewEquityAsync(string ticker)
    {
        await IdentitySchema.ApplyAsync(postgres.ConnectionString);
        await MasterSchema.ApplyAsync(postgres.ConnectionString);
        await using var connection = await OpenAsync();
        var instrumentId = Guid.CreateVersion7();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO instrument (instrument_id, kind, subtype, status, name, currency)
            VALUES (@instrument_id, 'Equity', NULL, 'Active', @ticker, 'BRL');

            INSERT INTO instrument_aliases (alias_id, instrument_id, id_type, id_value, source_system)
            VALUES (@alias_id, @instrument_id, 'TICKER', @ticker, 'inoa');
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("alias_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("ticker", ticker);
        await command.ExecuteNonQueryAsync();
        return instrumentId;
    }

    private static EventEnvelope<InstrumentCandidate> Candidate(
        Guid instrumentId,
        DateTimeOffset observedAt,
        params (string Path, object Value)[] claims) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.InstrumentCandidate,
            1,
            instrumentId.ToString(),
            observedAt,
            "batch-read",
            null,
            new InstrumentCandidate(
                instrumentId.ToString(),
                "inoa",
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

    private static async Task<ReadHeader> HeaderAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT status, version, held_paths FROM instrument_read WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), "Instrumento ausente da projeção.");
        return new ReadHeader(reader.GetString(0), reader.GetInt64(1), reader.GetFieldValue<string[]>(2));
    }

    private static async Task<int> CountAsync(NpgsqlConnection connection, string table, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT count(*) FROM {table} WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private sealed record ReadHeader(string Status, long Version, IReadOnlyList<string> HeldPaths);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
