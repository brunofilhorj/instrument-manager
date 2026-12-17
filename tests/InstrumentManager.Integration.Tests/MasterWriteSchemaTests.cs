using InstrumentManager.Master.Persistence;
using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class MasterWriteSchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Migration_is_idempotent_and_claim_rejects_update_and_delete()
    {
        await ApplyAsync();
        await ApplyAsync();

        await using var connection = await OpenAsync();
        Assert.True(await TableExistsAsync(connection, "instrument"));
        Assert.True(await TableExistsAsync(connection, "security"));
        Assert.True(await TableExistsAsync(connection, "claim"));
        Assert.True(await TableExistsAsync(connection, "shadow_divergence"));
        Assert.True(await TableExistsAsync(connection, "resolved_field"));
        Assert.True(await TableExistsAsync(connection, "outbox"));

        var instrumentId = await InsertInstrumentAsync(connection);
        var claimId = await InsertClaimAsync(connection, instrumentId);
        await using (var mode = new NpgsqlCommand(
            "SELECT mode FROM claim WHERE claim_id = @claim_id",
            connection))
        {
            mode.Parameters.AddWithValue("claim_id", claimId);
            Assert.Equal("Active", await mode.ExecuteScalarAsync());
        }

        var update = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(connection, "UPDATE claim SET path = 'name' WHERE claim_id = @claim_id", claimId));
        Assert.Contains("append-only", update.MessageText, StringComparison.Ordinal);

        var delete = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(connection, "DELETE FROM claim WHERE claim_id = @claim_id", claimId));
        Assert.Contains("append-only", delete.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resolved_field_stores_market_validity_and_recorded_at()
    {
        await ApplyAsync();
        await using var connection = await OpenAsync();
        var instrumentId = await InsertInstrumentAsync(connection);
        var claimId = await InsertClaimAsync(connection, instrumentId);
        var validFrom = new DateOnly(2024, 3, 15);
        var recordedAt = new DateTimeOffset(2024, 3, 16, 12, 30, 0, TimeSpan.Zero);

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO resolved_field (
                instrument_id, path, value, winning_claim_id, valid_from, valid_to, recorded_at)
            VALUES (
                @instrument_id, 'name', '"Eletrobras"'::jsonb, @claim_id, @valid_from, NULL, @recorded_at)
            """,
            connection);
        insert.Parameters.AddWithValue("instrument_id", instrumentId);
        insert.Parameters.AddWithValue("claim_id", claimId);
        insert.Parameters.AddWithValue("valid_from", validFrom);
        insert.Parameters.AddWithValue("recorded_at", recordedAt);
        await insert.ExecuteNonQueryAsync();

        await using var read = new NpgsqlCommand(
            """
            SELECT valid_from, valid_to, recorded_at
            FROM resolved_field
            WHERE instrument_id = @instrument_id AND path = 'name'
            """,
            connection);
        read.Parameters.AddWithValue("instrument_id", instrumentId);
        await using var reader = await read.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(validFrom, reader.GetFieldValue<DateOnly>(0));
        Assert.True(reader.IsDBNull(1));
        Assert.Equal(recordedAt, reader.GetFieldValue<DateTimeOffset>(2));
    }

    [Fact]
    public async Task Outbox_rejects_a_repeated_event_id()
    {
        await ApplyAsync();
        await using var connection = await OpenAsync();
        var eventId = "evt-" + Guid.CreateVersion7().ToString("n");

        await InsertOutboxAsync(connection, eventId);
        var conflict = await Assert.ThrowsAsync<PostgresException>(() => InsertOutboxAsync(connection, eventId));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, conflict.SqlState);
    }

    private async Task ApplyAsync()
    {
        await IdentitySchema.ApplyAsync(postgres.ConnectionString);
        await MasterSchema.ApplyAsync(postgres.ConnectionString);
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<bool> TableExistsAsync(NpgsqlConnection connection, string name)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM information_schema.tables
                WHERE table_schema = 'public' AND table_name = @name)
            """,
            connection);
        command.Parameters.AddWithValue("name", name);
        return await command.ExecuteScalarAsync() is true;
    }

    private static async Task<Guid> InsertInstrumentAsync(NpgsqlConnection connection)
    {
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

    private static async Task<Guid> InsertClaimAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        var claimId = Guid.CreateVersion7();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO claim (
                claim_id, instrument_id, path, value, source_id, observed_at, recorded_at, confidence)
            VALUES (
                @claim_id, @instrument_id, 'name', '"Eletrobras"'::jsonb, 'inoa',
                @observed_at, @recorded_at, 1)
            """,
            connection);
        command.Parameters.AddWithValue("claim_id", claimId);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        var at = new DateTimeOffset(2024, 3, 16, 12, 0, 0, TimeSpan.Zero);
        command.Parameters.AddWithValue("observed_at", at);
        command.Parameters.AddWithValue("recorded_at", at);
        await command.ExecuteNonQueryAsync();
        return claimId;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, Guid claimId)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("claim_id", claimId);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task InsertOutboxAsync(NpgsqlConnection connection, string eventId)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO outbox (
                event_id, type, schema_version, subject, occurred_at, payload)
            VALUES (
                @event_id, 'instrument.created', 1, @subject, @occurred_at, '{}'::jsonb)
            """,
            connection);
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.AddWithValue("subject", Guid.CreateVersion7().ToString());
        command.Parameters.AddWithValue("occurred_at", new DateTimeOffset(2024, 3, 16, 12, 0, 0, TimeSpan.Zero));
        await command.ExecuteNonQueryAsync();
    }
}
