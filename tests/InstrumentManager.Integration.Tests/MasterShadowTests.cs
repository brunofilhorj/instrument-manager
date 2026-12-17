using System.Diagnostics.Metrics;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class MasterShadowTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset FirstAt = new(2026, 12, 17, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Different_shadow_value_records_divergence_without_changing_instrument_state_or_events()
    {
        var master = new MasterTestBed(postgres.ConnectionString);
        var instrumentId = await master.NewInstrumentAsync(
            InstrumentKind.Equity,
            "SHDW3",
            (IdentifierType.TICKER, "SHDW3"));
        await master.ApplyAsync(
            instrumentId,
            FirstAt,
            "active-test",
            MasterTestBed.Claims(("name", "Active name"), ("equity.lotSize", 100m)));
        var instrumentEventsBefore = await CountInstrumentEventsAsync(instrumentId);
        using var metrics = new ShadowMetricCapture();

        await master.ApplyAsync(
            instrumentId,
            FirstAt.AddMinutes(1),
            "shadow-test",
            [Claim("name", "Shadow name", "Shadow")]);

        await using var connection = await OpenAsync();
        Assert.Equal("Active name", await ReadFieldAsync(connection, instrumentId, "name"));
        Assert.Equal(1, await ReadVersionAsync(connection, instrumentId));
        Assert.Equal(instrumentEventsBefore, await CountInstrumentEventsAsync(instrumentId));
        Assert.Equal(1, await CountAsync(
            connection,
            "SELECT count(*) FROM shadow_divergence WHERE instrument_id = @instrument_id AND path = 'name'",
            instrumentId));
        Assert.Equal(1, await CountAsync(
            connection,
            "SELECT count(*) FROM outbox WHERE subject = @subject AND type = @type",
            instrumentId,
            EventTypes.DqShadowDivergenceDetected));
        Assert.Equal(1, metrics.Divergences);

        var payload = await ReadDivergencePayloadAsync(connection, instrumentId);
        Assert.Equal("Active name", payload.GetProperty("ActiveValue").GetString());
        Assert.Equal("Shadow name", payload.GetProperty("ShadowValue").GetString());
        Assert.Equal("shadow-test", payload.GetProperty("SourceId").GetString());
        Assert.Equal("Overruled", payload.GetProperty("Outcome").GetString());
    }

    [Fact]
    public async Task Missing_shadow_field_counts_as_coverage_only_for_that_path()
    {
        var master = new MasterTestBed(postgres.ConnectionString);
        var instrumentId = await master.NewInstrumentAsync(
            InstrumentKind.Equity,
            "COVR3",
            (IdentifierType.TICKER, "COVR3"));
        await master.ApplyAsync(
            instrumentId,
            FirstAt,
            "active-test",
            MasterTestBed.Claims(
                ("name", "Same name"),
                ("identifiers.CNPJ", "12345678000190")));
        using var metrics = new ShadowMetricCapture();

        await master.ApplyAsync(
            instrumentId,
            FirstAt.AddMinutes(1),
            "shadow-test",
            [Claim("name", "Same name", "Shadow")]);

        await using var connection = await OpenAsync();
        Assert.Equal(0, await CountAsync(
            connection,
            "SELECT count(*) FROM shadow_divergence WHERE instrument_id = @instrument_id AND path = 'identifiers.CNPJ'",
            instrumentId));
        Assert.Equal(1, metrics.CoverageMissingFor("identifiers.CNPJ"));
        Assert.Equal("12345678000190", await ReadFieldAsync(connection, instrumentId, "identifiers.CNPJ"));
    }

    [Fact]
    public async Task Activation_uses_new_active_claims_without_promoting_shadow_history()
    {
        var master = new MasterTestBed(
            postgres.ConnectionString,
            new AdjustableRegistryConfig<FieldPolicySet>(
                RegistryConfigs.SeedWithSourceOrder("shadow-test", "active-test", "inoa", "nelogica", "pricing"),
                null));
        var instrumentId = await master.NewInstrumentAsync(
            InstrumentKind.Equity,
            "ACTV3",
            (IdentifierType.TICKER, "ACTV3"));
        await master.ApplyAsync(instrumentId, FirstAt, "active-test", MasterTestBed.Claims(("name", "Active value")));
        await master.ApplyAsync(
            instrumentId,
            FirstAt.AddMinutes(1),
            "shadow-test",
            [Claim("name", "Historical shadow value", "Shadow")]);

        await master.ApplyAsync(
            instrumentId,
            FirstAt.AddMinutes(2),
            "shadow-test",
            [Claim("name", "Post-activation value", "Active")]);

        await using var connection = await OpenAsync();
        Assert.Equal("Post-activation value", await ReadFieldAsync(connection, instrumentId, "name"));

        await using var command = new NpgsqlCommand(
            """
            SELECT mode, value::text
            FROM claim
            WHERE instrument_id = @instrument_id AND source_id = 'shadow-test'
            ORDER BY observed_at
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("Shadow", reader.GetString(0));
        using (var history = JsonDocument.Parse(reader.GetString(1)))
            Assert.Equal("Historical shadow value", history.RootElement.GetString());
        Assert.True(await reader.ReadAsync());
        Assert.Equal("Active", reader.GetString(0));
        using (var activated = JsonDocument.Parse(reader.GetString(1)))
            Assert.Equal("Post-activation value", activated.RootElement.GetString());
        Assert.False(await reader.ReadAsync());
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static CandidateClaim Claim(string path, string value, string mode) =>
        new(path, JsonSerializer.SerializeToElement(value), null, null, mode);

    private async Task<long> CountInstrumentEventsAsync(Guid instrumentId)
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM outbox
            WHERE subject = @subject
              AND type = ANY(@types)
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue(
            "types",
            new[]
            {
                EventTypes.InstrumentCreated,
                EventTypes.InstrumentUpdated,
                EventTypes.InstrumentStatusChanged,
                EventTypes.InstrumentState,
            });
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<long> ReadVersionAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT version FROM instrument_read WHERE instrument_id = @instrument_id",
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string> ReadFieldAsync(NpgsqlConnection connection, Guid instrumentId, string path)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT value::text
            FROM instrument_read_field
            WHERE instrument_id = @instrument_id AND path = @path AND valid_to IS NULL
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        command.Parameters.AddWithValue("path", path);
        var json = (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException($"Read model field '{path}' is missing.");
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetString()
            ?? throw new InvalidOperationException($"Read model field '{path}' is not a string.");
    }

    private static async Task<int> CountAsync(
        NpgsqlConnection connection,
        string sql,
        Guid instrumentId,
        string? eventType = null)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        if (sql.Contains("@subject", StringComparison.Ordinal))
            command.Parameters.AddWithValue("subject", instrumentId.ToString());
        else
            command.Parameters.AddWithValue("instrument_id", instrumentId);
        if (eventType is not null)
            command.Parameters.AddWithValue("type", eventType);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<JsonElement> ReadDivergencePayloadAsync(NpgsqlConnection connection, Guid instrumentId)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT payload::text
            FROM outbox
            WHERE subject = @subject AND type = @type
            """,
            connection);
        command.Parameters.AddWithValue("subject", instrumentId.ToString());
        command.Parameters.AddWithValue("type", EventTypes.DqShadowDivergenceDetected);
        var json = (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Shadow divergence event is missing.");
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed class ShadowMetricCapture : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly Dictionary<string, int> _missingCoverageByPath = new(StringComparer.Ordinal);

        public long Divergences { get; private set; }

        public ShadowMetricCapture()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == "InstrumentManager.Master")
                    listener.EnableMeasurementEvents(instrument);
            };
            _listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            {
                if (instrument.Name == "master.shadow.divergences")
                    Divergences += measurement;
                if (instrument.Name != "master.shadow.coverage")
                    return;

                string? path = null;
                var covered = true;
                foreach (var tag in tags)
                {
                    if (tag.Key == "field.path")
                        path = tag.Value as string;
                    else if (tag.Key == "covered" && tag.Value is bool value)
                        covered = value;
                }

                if (!covered && path is not null)
                    _missingCoverageByPath[path] = _missingCoverageByPath.GetValueOrDefault(path) + 1;
            });
            _listener.Start();
        }

        public int CoverageMissingFor(string path) =>
            _missingCoverageByPath.GetValueOrDefault(path);

        public void Dispose() => _listener.Dispose();
    }
}
