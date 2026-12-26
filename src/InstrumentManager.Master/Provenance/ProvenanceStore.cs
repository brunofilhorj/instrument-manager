using System.Data;
using System.Text.Json;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using Npgsql;

namespace InstrumentManager.Master.Provenance;

/// <summary>Reads the write model of one instrument, without changing anything.</summary>
public sealed class ProvenanceStore(NpgsqlDataSource dataSource)
{
    /// <summary>Recent claims returned per path: a daily source adds one a day to each.</summary>
    public const int ClaimsPerPath = 20;

    /// <param name="includeShadow">Whether the claims of sources in Shadow come along.</param>
    public async Task<InstrumentProvenance?> FindAsync(
        Guid instrumentId,
        bool includeShadow,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        // One snapshot for all the queries: a candidate applied in between would leave a value without its claim.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var header = await LoadHeaderAsync(connection, instrumentId, cancellationToken);
        if (header is null)
            return null;

        return new InstrumentProvenance(
            instrumentId,
            header.Name,
            header.Segment,
            header.Market,
            await LoadSecurityAsync(connection, instrumentId, header, cancellationToken),
            await LoadAliasesAsync(connection, instrumentId, cancellationToken),
            await LoadCurrentLinesAsync(connection, instrumentId, cancellationToken),
            await LoadFieldsAsync(connection, instrumentId, includeShadow, cancellationToken));
    }

    private static async Task<Header?> LoadHeaderAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        var headers = await QueryAsync(
            connection,
            """
            SELECT i.name, i.segment, i.market, s.security_id, s.isin, s.share_class
            FROM instrument i
            LEFT JOIN security s ON s.security_id = i.security_id
            WHERE i.instrument_id = @instrument_id
            """,
            instrumentId,
            reader => new Header(
                reader.GetString(0),
                Text(reader, 1),
                Text(reader, 2),
                reader.IsDBNull(3) ? null : reader.GetGuid(3),
                Text(reader, 4),
                Text(reader, 5)),
            cancellationToken);
        return headers.SingleOrDefault();
    }

    private static async Task<SecurityReference?> LoadSecurityAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        Header header,
        CancellationToken cancellationToken)
    {
        if (header.SecurityId is not { } securityId)
            return null;

        var others = await QueryAsync(
            connection,
            """
            SELECT other.instrument_id, other.name, other.status, other.segment, other.market,
                   ARRAY(
                       SELECT DISTINCT alias.id_value
                       FROM instrument_aliases alias
                       WHERE alias.instrument_id = other.instrument_id
                         AND alias.id_type = @ticker_type
                         AND alias.valid_to IS NULL
                       ORDER BY alias.id_value)
            FROM instrument other
            WHERE other.security_id = @security_id AND other.instrument_id <> @instrument_id
            ORDER BY other.name, other.instrument_id
            """,
            instrumentId,
            reader => new RelatedInstrument(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                Text(reader, 3),
                Text(reader, 4),
                reader.GetFieldValue<string[]>(5)),
            cancellationToken,
            ("security_id", securityId),
            ("ticker_type", nameof(IdentifierType.TICKER)));
        return new SecurityReference(securityId, header.Isin, header.ShareClass, others);
    }

    private static Task<IReadOnlyList<AliasPeriod>> LoadAliasesAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        CancellationToken cancellationToken) =>
        QueryAsync(
            connection,
            """
            SELECT id_type, id_value, source_system, valid_from, valid_to
            FROM instrument_aliases
            WHERE instrument_id = @instrument_id
            ORDER BY (valid_to IS NULL) DESC, id_type, valid_from DESC NULLS LAST, id_value
            """,
            instrumentId,
            reader => new AliasPeriod(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), Date(reader, 3), Date(reader, 4)),
            cancellationToken);

    private static Task<IReadOnlyList<CurrentLine>> LoadCurrentLinesAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        CancellationToken cancellationToken) =>
        QueryAsync(
            connection,
            """
            SELECT source_system, line_id, reported_on, trading_start
            FROM instrument_current_line
            WHERE instrument_id = @instrument_id
            ORDER BY source_system
            """,
            instrumentId,
            reader => new CurrentLine(reader.GetString(0), reader.GetString(1), Date(reader, 2), Date(reader, 3)),
            cancellationToken);

    private static async Task<IReadOnlyList<FieldProvenance>> LoadFieldsAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        bool includeShadow,
        CancellationToken cancellationToken)
    {
        var values = await LoadValuesAsync(connection, instrumentId, cancellationToken);
        var claims = await LoadClaimsAsync(connection, instrumentId, includeShadow, cancellationToken);
        var valuesByPath = values.ToLookup(row => row.Path, row => row.Value);
        var claimsByPath = claims.ToLookup(row => row.Path);
        return values.Select(row => row.Path)
            .Concat(claims.Select(row => row.Path))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .Select(path => new FieldProvenance(
                path,
                valuesByPath[path].ToArray(),
                claimsByPath[path].Select(row => row.Claim).ToArray(),
                claimsByPath[path].Select(row => row.Total).FirstOrDefault()))
            .ToArray();
    }

    private static Task<IReadOnlyList<(string Path, ResolvedValue Value)>> LoadValuesAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        CancellationToken cancellationToken) =>
        QueryAsync(
            connection,
            """
            SELECT path, value::text, winning_claim_id, valid_from, valid_to, recorded_at
            FROM resolved_field
            WHERE instrument_id = @instrument_id
            ORDER BY path, (valid_to IS NULL) DESC, valid_from DESC, recorded_at DESC
            """,
            instrumentId,
            reader => (
                reader.GetString(0),
                new ResolvedValue(
                    Json(reader, 1),
                    reader.GetGuid(2),
                    reader.GetFieldValue<DateOnly>(3),
                    Date(reader, 4),
                    reader.GetFieldValue<DateTimeOffset>(5))),
            cancellationToken);

    private static Task<IReadOnlyList<(string Path, ClaimEvidence Claim, long Total)>> LoadClaimsAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        bool includeShadow,
        CancellationToken cancellationToken) =>
        QueryAsync(
            connection,
            """
            SELECT claim_id, path, value::text, source_id, mode, observed_at, recorded_at, valid_from, valid_to,
                   confidence, revoked, batch_id, total
            FROM (
                SELECT claim.*,
                       row_number() OVER (PARTITION BY path ORDER BY recorded_at DESC, observed_at DESC, claim_id DESC) AS position,
                       count(*) OVER (PARTITION BY path) AS total
                FROM claim
                WHERE instrument_id = @instrument_id AND (@include_shadow OR mode <> @shadow_mode)
            ) AS ranked
            WHERE position <= @claims_per_path
               OR claim_id IN (SELECT winning_claim_id FROM resolved_field WHERE instrument_id = @instrument_id)
            ORDER BY path, position
            """,
            instrumentId,
            reader => (
                reader.GetString(1),
                new ClaimEvidence(
                    reader.GetGuid(0),
                    Json(reader, 2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetFieldValue<DateTimeOffset>(5),
                    reader.GetFieldValue<DateTimeOffset>(6),
                    Date(reader, 7),
                    Date(reader, 8),
                    reader.GetDouble(9),
                    reader.GetBoolean(10),
                    Text(reader, 11)),
                reader.GetInt64(12)),
            cancellationToken,
            ("include_shadow", includeShadow),
            ("shadow_mode", nameof(SourceMode.Shadow)),
            ("claims_per_path", ClaimsPerPath));

    private static async Task<IReadOnlyList<T>> QueryAsync<T>(
        NpgsqlConnection connection,
        string sql,
        Guid instrumentId,
        Func<NpgsqlDataReader, T> read,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            rows.Add(read(reader));

        return rows;
    }

    private static string? Text(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static DateOnly? Date(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateOnly>(ordinal);

    private static JsonElement Json(NpgsqlDataReader reader, int ordinal) =>
        JsonSerializer.Deserialize<JsonElement>(reader.GetString(ordinal));

    private sealed record Header(
        string Name, string? Segment, string? Market, Guid? SecurityId, string? Isin, string? ShareClass);
}
