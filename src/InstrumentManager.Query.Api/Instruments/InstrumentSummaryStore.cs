using InstrumentManager.Domain;
using Npgsql;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Lista o resumo vigente a partir das colunas de <c>instrument_read</c>, sem ler os campos de cada instrumento.
/// São duas consultas por página, qualquer que seja o tamanho: os cabeçalhos e os aliases deles.
/// </summary>
public sealed class InstrumentSummaryStore(NpgsqlDataSource dataSource)
{
    public async Task<InstrumentListView> ListAsync(InstrumentListFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await LoadRowsAsync(connection, filter, cancellationToken);
        // A linha a mais só diz se existe outra página.
        var hasMore = rows.Count > filter.Limit;
        var page = rows.Take(filter.Limit).ToList();
        if (page.Count == 0)
            return new InstrumentListView([], null);

        var aliases = await LoadAliasesAsync(connection, page.Select(row => row.InstrumentId).ToArray(), cancellationToken);
        var items = page.Select(row => row with { Aliases = aliases[row.InstrumentId].ToList() }).ToList();
        return new InstrumentListView(items, hasMore ? items[^1].InstrumentId.ToString() : null);
    }

    private static async Task<IReadOnlyList<InstrumentSummaryView>> LoadRowsAsync(
        NpgsqlConnection connection,
        InstrumentListFilter filter,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand { Connection = connection };
        command.CommandText =
            $"""
            SELECT instrument_id, kind, status, version, issuer_cnpj, issuer_name, indexer, maturity_date
            FROM instrument_read
            WHERE {string.Join(" AND ", Conditions(filter, command.Parameters))}
            ORDER BY instrument_id
            LIMIT @row_limit
            """;
        command.Parameters.AddWithValue("row_limit", filter.Limit + 1);

        var rows = new List<InstrumentSummaryView>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new InstrumentSummaryView(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt64(3),
                [],
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetFieldValue<DateOnly>(7)));
        }

        return rows;
    }

    // Só entram as condições pedidas, para o PostgreSQL escolher o índice. Os valores vão sempre por parâmetro.
    private static List<string> Conditions(InstrumentListFilter filter, NpgsqlParameterCollection parameters)
    {
        var conditions = new List<string>();
        Add(filter.Status is null ? "status <> @status" : "status = @status",
            "status", (filter.Status ?? InstrumentStatus.Pending).ToString());
        Add("kind = @kind", "kind", filter.Kind?.ToString());
        Add("issuer_cnpj = @issuer_cnpj", "issuer_cnpj", filter.IssuerCnpj);
        Add("indexer = @indexer", "indexer", filter.Indexer);
        Add("maturity_date >= @maturity_from", "maturity_from", filter.MaturityFrom);
        Add("maturity_date <= @maturity_to", "maturity_to", filter.MaturityTo);
        Add("instrument_id > @after", "after", filter.After);
        return conditions;

        void Add(string condition, string name, object? value)
        {
            if (value is null)
                return;

            conditions.Add(condition);
            parameters.AddWithValue(name, value);
        }
    }

    private static async Task<ILookup<Guid, AliasView>> LoadAliasesAsync(
        NpgsqlConnection connection,
        Guid[] instrumentIds,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT instrument_id, id_type, id_value, source_system
            FROM instrument_read_alias
            WHERE instrument_id = ANY(@instrument_ids)
              AND valid_to IS NULL
            ORDER BY id_type, id_value
            """,
            connection);
        command.Parameters.AddWithValue("instrument_ids", instrumentIds);

        var aliases = new List<(Guid InstrumentId, AliasView Alias)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            aliases.Add((reader.GetGuid(0), new AliasView(reader.GetString(1), reader.GetString(2), reader.GetString(3))));

        return aliases.ToLookup(row => row.InstrumentId, row => row.Alias);
    }
}
