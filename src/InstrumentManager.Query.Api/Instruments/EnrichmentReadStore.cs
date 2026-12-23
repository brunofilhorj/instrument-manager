using System.Text.Json;
using Npgsql;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>Reads <c>enrichment_read</c>, which the Enrichment host writes.</summary>
public sealed class EnrichmentReadStore(NpgsqlDataSource dataSource)
{
    /// <summary>Adds to each instrument the content of the types, with an empty list for a type without any.</summary>
    public async Task<IReadOnlyList<InstrumentView>> AttachAsync(
        IReadOnlyList<InstrumentView> instruments,
        IReadOnlyList<string> types,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instruments);
        ArgumentNullException.ThrowIfNull(types);
        var found = instruments.Count == 0 || types.Count == 0
            ? Enumerable.Empty<Row>().ToLookup(row => (row.InstrumentId, row.Type), row => row.View)
            : await LoadAsync(instruments, types, cancellationToken);
        return instruments
            .Select(instrument => instrument with
            {
                Enrichments = types.ToDictionary(
                    type => type,
                    type => (IReadOnlyList<EnrichmentView>)found[(instrument.InstrumentId.ToString(), type)].ToArray()),
            })
            .ToArray();
    }

    private async Task<ILookup<(string InstrumentId, string Type), EnrichmentView>> LoadAsync(
        IReadOnlyList<InstrumentView> instruments,
        IReadOnlyList<string> types,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT instrument_id, type, source_id, item_key, observed_at, version, schema_version, payload::text
            FROM enrichment_read
            WHERE instrument_id = ANY(@instrument_ids) AND type = ANY(@types)
            ORDER BY instrument_id, type, source_id, item_key
            """);
        command.Parameters.AddWithValue("instrument_ids", instruments.Select(instrument => instrument.InstrumentId.ToString()).ToArray());
        command.Parameters.AddWithValue("types", types.ToArray());

        var rows = new List<Row>();
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new Row(
                    reader.GetString(0),
                    reader.GetString(1),
                    new EnrichmentView(
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.GetFieldValue<DateTimeOffset>(4),
                        reader.GetInt64(5),
                        reader.GetInt32(6),
                        JsonSerializer.Deserialize<JsonElement>(reader.GetString(7)))));
            }
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            // The Enrichment host has not run in this environment yet, so there is no enrichment.
        }

        return rows.ToLookup(row => (row.InstrumentId, row.Type), row => row.View);
    }

    private sealed record Row(string InstrumentId, string Type, EnrichmentView View);
}
