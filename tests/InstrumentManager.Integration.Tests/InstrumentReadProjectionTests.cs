using InstrumentManager.Domain;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class InstrumentReadProjectionTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset FirstAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private MasterTestBed Master => new(postgres.ConnectionString);

    [Fact]
    public async Task Published_instrument_is_projected_with_fields_aliases_and_version()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "PROJ3", (IdentifierType.TICKER, "PROJ3"));

        await Master.ApplyAsync(instrumentId, FirstAt, ("name", "Projecao SA"), ("equity.lotSize", 100m));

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
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "HELD3", (IdentifierType.TICKER, "HELD3"));
        await Master.ApplyAsync(instrumentId, FirstAt, ("equity.lotSize", 100m), ("equity.tickSize", 1m));

        await Master.ApplyAsync(instrumentId, FirstAt.AddMinutes(10), ("equity.lotSize", 200m), ("equity.tickSize", 2m));

        await using var connection = await OpenAsync();
        var header = await HeaderAsync(connection, instrumentId);
        Assert.Equal(1, header.Version);
        Assert.Contains("equity.lotSize", header.HeldPaths);
        Assert.Contains("equity.tickSize", header.HeldPaths);
    }

    [Fact]
    public async Task Pending_instrument_is_projected_as_pending_without_a_published_version()
    {
        var instrumentId = await Master.NewInstrumentAsync(InstrumentKind.Equity, "PEND3", (IdentifierType.TICKER, "PEND3"));

        await Master.ApplyAsync(instrumentId, FirstAt, ("identifiers.ISIN", "BRPENDACNOR1"), ("identifiers.ISIN", "BRPENDACNOR2"));

        await using var connection = await OpenAsync();
        var header = await HeaderAsync(connection, instrumentId);
        Assert.Equal(nameof(InstrumentStatus.Pending), header.Status);
        Assert.Equal(0, header.Version);
    }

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
}
