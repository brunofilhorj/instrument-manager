using InstrumentManager.Domain;
using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class InstrumentAliasSchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Migration_creates_partial_unique_indexes_and_leaves_isin_out()
    {
        await IdentitySchema.ApplyAsync(postgres.ConnectionString);
        await IdentitySchema.ApplyAsync(postgres.ConnectionString);

        await using var connection = await OpenAsync();
        var indexes = await IndexDefinitionsAsync(connection);

        var global = indexes[IdentitySchema.GlobalActiveIndex];
        var source = indexes[IdentitySchema.SourceActiveIndex];

        Assert.Contains("UNIQUE", global, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(id_type, id_value)", global, StringComparison.Ordinal);
        Assert.Contains("valid_to IS NULL", global, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("UNIQUE", source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(id_type, source_system, id_value)", source, StringComparison.Ordinal);
        Assert.Contains("valid_to IS NULL", source, StringComparison.OrdinalIgnoreCase);

        foreach (var type in IdentifierTypes.WithScope(IdentifierScope.Global))
        {
            Assert.Contains(Quoted(type), global, StringComparison.Ordinal);
            Assert.DoesNotContain(Quoted(type), source, StringComparison.Ordinal);
        }

        foreach (var type in IdentifierTypes.WithScope(IdentifierScope.Source))
        {
            Assert.Contains(Quoted(type), source, StringComparison.Ordinal);
            Assert.DoesNotContain(Quoted(type), global, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(Quoted(IdentifierType.ISIN), global, StringComparison.Ordinal);
        Assert.DoesNotContain(Quoted(IdentifierType.ISIN), source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Active_global_alias_is_unique_until_it_is_closed()
    {
        await IdentitySchema.ApplyAsync(postgres.ConnectionString);
        await using var connection = await OpenAsync();
        var first = await InsertInstrumentAsync(connection, "Eletrobras");
        var second = await InsertInstrumentAsync(connection, "Eletrobras fracionária");

        await InsertAliasAsync(connection, first, IdentifierType.B3_SECURITY_ID, "1001", validTo: null);

        var conflict = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertAliasAsync(connection, second, IdentifierType.B3_SECURITY_ID, "1001", validTo: null));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, conflict.SqlState);

        await CloseAliasAsync(connection, first, IdentifierType.B3_SECURITY_ID, "1001");
        await InsertAliasAsync(connection, second, IdentifierType.B3_SECURITY_ID, "1001", validTo: null);
    }

    [Fact]
    public async Task Isin_may_repeat_across_instruments_and_vendor_ids_are_unique_per_source()
    {
        await IdentitySchema.ApplyAsync(postgres.ConnectionString);
        await using var connection = await OpenAsync();
        var standard = await InsertInstrumentAsync(connection, "Eletrobras");
        var fractional = await InsertInstrumentAsync(connection, "Eletrobras fracionária");

        await InsertAliasAsync(connection, standard, IdentifierType.ISIN, "BRENBRACNOR2", validTo: null);
        await InsertAliasAsync(connection, fractional, IdentifierType.ISIN, "BRENBRACNOR2", validTo: null);

        await InsertAliasAsync(connection, standard, IdentifierType.VENDOR_ID, "inoa-1", validTo: null, sourceSystem: "inoa");
        await InsertAliasAsync(connection, fractional, IdentifierType.VENDOR_ID, "inoa-1", validTo: null, sourceSystem: "nelogica");

        var conflict = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertAliasAsync(connection, fractional, IdentifierType.VENDOR_ID, "inoa-1", validTo: null, sourceSystem: "inoa"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, conflict.SqlState);
    }

    private static string Quoted(IdentifierType type) => $"'{type}'";

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<Dictionary<string, string>> IndexDefinitionsAsync(NpgsqlConnection connection)
    {
        const string sql =
            """
            SELECT c.relname, pg_get_indexdef(i.indexrelid)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            JOIN pg_class t ON t.oid = i.indrelid
            WHERE t.relname = 'instrument_aliases'
            """;

        var indexes = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            indexes[reader.GetString(0)] = reader.GetString(1);

        return indexes;
    }

    private static async Task<Guid> InsertInstrumentAsync(NpgsqlConnection connection, string name)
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
                @instrument_id, 'Equity', NULL, 'Active', @name, 'BRL', @security_id, @issuer_id)
            """,
            connection);
        instrument.Parameters.AddWithValue("instrument_id", instrumentId);
        instrument.Parameters.AddWithValue("name", name);
        instrument.Parameters.AddWithValue("security_id", securityId);
        instrument.Parameters.AddWithValue("issuer_id", issuerId);
        await instrument.ExecuteNonQueryAsync();

        return instrumentId;
    }

    private static async Task InsertAliasAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        IdentifierType type,
        string value,
        DateOnly? validTo,
        string sourceSystem = "inoa")
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO instrument_aliases (
                alias_id, instrument_id, id_type, id_value, source_system, valid_from, valid_to)
            VALUES (
                @alias_id, @instrument_id, @id_type, @id_value, @source_system, @valid_from, @valid_to)
            """,
            connection);
        command.Parameters.AddWithValue("alias_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("id_type", type.ToString());
        command.Parameters.AddWithValue("id_value", value);
        command.Parameters.AddWithValue("source_system", sourceSystem);
        command.Parameters.AddWithValue("valid_from", new DateOnly(2020, 1, 2));
        command.Parameters.AddWithValue("valid_to", (object?)validTo ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task CloseAliasAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        IdentifierType type,
        string value)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE instrument_aliases
            SET valid_to = @valid_to
            WHERE instrument_id = @instrument_id AND id_type = @id_type AND id_value = @id_value
            """,
            connection);
        command.Parameters.AddWithValue("valid_to", new DateOnly(2024, 12, 31));
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("id_type", type.ToString());
        command.Parameters.AddWithValue("id_value", value);
        await command.ExecuteNonQueryAsync();
    }
}
