using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Quality.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Quality.Shadow;

/// <summary>
/// Relatório Shadow por fonte. Cada <c>dq.shadow-divergence-detected</c> vira uma linha; o mesmo
/// <c>EventId</c> não entra de novo. Divergência Shadow não abre issue.
/// </summary>
public sealed class ShadowReportStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    public async Task RecordAsync(
        EventEnvelope<object> envelope,
        DqShadowDivergenceDetected divergence,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(divergence);
        var row = Describe(envelope, divergence);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await ConsumedEventSql.TryBeginAsync(
                connection, transaction, row.EventId, envelope.Type, clock.GetUtcNow(), cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        await InsertAsync(connection, transaction, row, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<ShadowSourceReport> ReportAsync(string sourceId, CancellationToken cancellationToken)
    {
        var source = Required(sourceId, nameof(sourceId));
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT instrument_id, path, active_value::text, shadow_value::text, outcome, detected_at
            FROM shadow_report
            WHERE source_id = @sourceId
            ORDER BY path, detected_at, shadow_report_id
            """,
            connection);
        command.Parameters.AddWithValue("sourceId", source);

        var rows = new List<ShadowDivergenceRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ShadowDivergenceRow(
                reader.GetString(0),
                reader.GetString(1),
                ParseJson(reader.GetString(2)),
                ParseJson(reader.GetString(3)),
                reader.GetString(4),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return ToReport(source, rows);
    }

    private static async Task InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ShadowRow row,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO shadow_report (
                shadow_report_id, event_id, source_id, instrument_id, path,
                active_value, shadow_value, outcome, detected_at)
            VALUES (
                @shadowReportId, @eventId, @sourceId, @instrumentId, @path,
                @activeValue, @shadowValue, @outcome, @detectedAt)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("shadowReportId", Guid.CreateVersion7());
        command.Parameters.AddWithValue("eventId", row.EventId);
        command.Parameters.AddWithValue("sourceId", row.SourceId);
        command.Parameters.AddWithValue("instrumentId", row.InstrumentId);
        command.Parameters.AddWithValue("path", row.Path);
        command.Parameters.Add(JsonParameter("activeValue", row.ActiveValue));
        command.Parameters.Add(JsonParameter("shadowValue", row.ShadowValue));
        command.Parameters.AddWithValue("outcome", row.Outcome);
        command.Parameters.AddWithValue("detectedAt", row.DetectedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static ShadowSourceReport ToReport(string sourceId, IReadOnlyList<ShadowDivergenceRow> rows)
    {
        var byPath = rows
            .GroupBy(row => row.Path, StringComparer.Ordinal)
            .Select(group => new ShadowPathReport(
                group.Key,
                group.Count(),
                group.Select(row => new ShadowDivergenceReport(
                    row.InstrumentId, row.ActiveValue, row.ShadowValue, row.Outcome, row.DetectedAt)).ToArray()))
            .ToArray();

        return new ShadowSourceReport(
            sourceId,
            rows.Count,
            byPath.Select(path => path.Path).ToArray(),
            byPath);
    }

    private static ShadowRow Describe(EventEnvelope<object> envelope, DqShadowDivergenceDetected divergence)
    {
        RequireJson(divergence.ActiveValue, nameof(divergence.ActiveValue));
        RequireJson(divergence.ShadowValue, nameof(divergence.ShadowValue));
        return new ShadowRow(
            Required(envelope.EventId, nameof(envelope.EventId)),
            Required(divergence.SourceId, nameof(divergence.SourceId)),
            Required(divergence.InstrumentId, nameof(divergence.InstrumentId)),
            Required(divergence.Path, nameof(divergence.Path)),
            divergence.ActiveValue.Clone(),
            divergence.ShadowValue.Clone(),
            Required(divergence.Outcome, nameof(divergence.Outcome)),
            envelope.OccurredAt);
    }

    private static void RequireJson(JsonElement value, string name)
    {
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            throw new InvalidOperationException($"'{name}' é obrigatório no dq.shadow-divergence-detected.");
    }

    private static string Required(string? value, string name)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new InvalidOperationException($"'{name}' é obrigatório no dq.shadow-divergence-detected.");

        return trimmed;
    }

    private static NpgsqlParameter JsonParameter(string name, JsonElement json) =>
        new(name, NpgsqlDbType.Jsonb) { Value = json.GetRawText() };

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed record ShadowRow(
        string EventId,
        string SourceId,
        string InstrumentId,
        string Path,
        JsonElement ActiveValue,
        JsonElement ShadowValue,
        string Outcome,
        DateTimeOffset DetectedAt);

    private sealed record ShadowDivergenceRow(
        string InstrumentId,
        string Path,
        JsonElement ActiveValue,
        JsonElement ShadowValue,
        string Outcome,
        DateTimeOffset DetectedAt);
}
