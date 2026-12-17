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
public sealed class MasterCandidateTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Apply_persists_claim_resolved_field_and_created_event_in_one_transaction()
    {
        var instrumentId = await NewInstrumentAsync();
        var observedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        var applier = Applier(observedAt);

        var result = await applier.ApplyAsync(Candidate(instrumentId, observedAt, "Eletrobras"), CancellationToken.None);

        Assert.Equal(EventTypes.InstrumentCreated, result.EventType);
        await using var connection = await OpenAsync();
        Assert.Equal(1, await CountAsync(connection, "claim", instrumentId));
        Assert.Equal(1, await CountAsync(connection, "resolved_field", instrumentId));
        Assert.Equal(EventTypes.InstrumentCreated, await EventTypeAsync(connection, instrumentId));
    }

    [Fact]
    public async Task Reprocess_does_not_append_claim_resolved_field_or_event()
    {
        var instrumentId = await NewInstrumentAsync();
        var observedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        var applier = Applier(observedAt);
        var candidate = Candidate(instrumentId, observedAt, "Eletrobras");

        await applier.ApplyAsync(candidate, CancellationToken.None);
        await using var connection = await OpenAsync();
        var outboxAfterFirst = await CountAsync(connection, "outbox", instrumentId);

        var again = await applier.ApplyAsync(candidate, CancellationToken.None);

        Assert.False(again.Published);
        Assert.Equal(1, await CountAsync(connection, "claim", instrumentId));
        Assert.Equal(1, await CountAsync(connection, "resolved_field", instrumentId));
        Assert.Equal(outboxAfterFirst, await CountAsync(connection, "outbox", instrumentId));
    }

    [Fact]
    public async Task Changed_value_closes_the_previous_field_and_enqueues_updated()
    {
        var instrumentId = await NewInstrumentAsync();
        var observedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        var later = observedAt.AddMinutes(5);
        await Applier(observedAt).ApplyAsync(Candidate(instrumentId, observedAt, "Eletrobras"), CancellationToken.None);

        var result = await Applier(later).ApplyAsync(Candidate(instrumentId, later, "Eletrobras PN"), CancellationToken.None);

        Assert.Equal(EventTypes.InstrumentUpdated, result.EventType);
        await using var connection = await OpenAsync();
        Assert.Equal(2, await CountAsync(connection, "claim", instrumentId));
        Assert.Equal(2, await CountAsync(connection, "resolved_field", instrumentId));
        Assert.Equal(1, await ScalarAsync(
            connection,
            """
            SELECT count(*)
            FROM resolved_field
            WHERE instrument_id = @instrument_id AND valid_to IS NULL
            """,
            instrumentId));
    }

    [Fact]
    public async Task Outbox_failure_rolls_back_the_claim()
    {
        var instrumentId = await NewInstrumentAsync();
        var observedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        await using var connection = await OpenAsync();
        await using (var trigger = new NpgsqlCommand(
            """
            CREATE OR REPLACE FUNCTION reject_outbox_for_test()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $$
            BEGIN
                RAISE EXCEPTION 'outbox blocked';
            END;
            $$;

            CREATE TRIGGER trg_test_block_outbox
                BEFORE INSERT ON outbox
                FOR EACH ROW
                EXECUTE FUNCTION reject_outbox_for_test();
            """,
            connection))
        {
            await trigger.ExecuteNonQueryAsync();
        }

        try
        {
            await Assert.ThrowsAnyAsync<PostgresException>(() =>
                Applier(observedAt).ApplyAsync(Candidate(instrumentId, observedAt, "Eletrobras"), CancellationToken.None));
            Assert.Equal(0, await CountAsync(connection, "claim", instrumentId));
            Assert.Equal(0, await CountAsync(connection, "outbox", instrumentId));
        }
        finally
        {
            await using var drop = new NpgsqlCommand(
                """
                DROP TRIGGER IF EXISTS trg_test_block_outbox ON outbox;
                DROP FUNCTION IF EXISTS reject_outbox_for_test();
                """,
                connection);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private CandidateApplier Applier(DateTimeOffset now) =>
        new(
            NpgsqlDataSource.Create(postgres.ConnectionString),
            new SurvivorshipEngine(),
            RegistryConfigs.SeedFieldPolicy,
            new InstrumentReadProjector(),
            new InstrumentStateReader(),
            new FixedTime(now));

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

    private static EventEnvelope<InstrumentCandidate> Candidate(Guid instrumentId, DateTimeOffset observedAt, string name) =>
        new(
            Guid.CreateVersion7().ToString(),
            EventTypes.InstrumentCandidate,
            1,
            instrumentId.ToString(),
            observedAt,
            "batch-1",
            null,
            new InstrumentCandidate(
                instrumentId.ToString(),
                "inoa",
                observedAt,
                1,
                [new CandidateClaim("name", JsonSerializer.SerializeToElement(name), null, null)],
                []));

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<int> CountAsync(NpgsqlConnection connection, string table, Guid instrumentId)
    {
        var column = table == "outbox" ? "subject" : "instrument_id";
        var value = table == "outbox" ? instrumentId.ToString() : (object)instrumentId;
        await using var command = new NpgsqlCommand(
            $"SELECT count(*) FROM {table} WHERE {column} = @id",
            connection);
        command.Parameters.AddWithValue("id", value);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<int> ScalarAsync(NpgsqlConnection connection, string sql, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<string> EventTypeAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT type FROM outbox WHERE subject = @subject",
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        var scalar = await command.ExecuteScalarAsync();
        return scalar as string ?? throw new InvalidOperationException("Evento ausente.");
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
