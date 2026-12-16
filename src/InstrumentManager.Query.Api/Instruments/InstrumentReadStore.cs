using System.Text.Json;
using InstrumentManager.Domain;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Lê o modelo de leitura (<c>instrument_read*</c>) gravado pelo Master. Nunca consulta o modelo de escrita.
/// Sem <c>asOf</c> devolve a visão vigente. Com <c>asOf</c> devolve o que valia no mercado naquela data.
/// </summary>
public sealed class InstrumentReadStore(NpgsqlDataSource dataSource)
{
    private const string CurrentField = "valid_to IS NULL";
    private const string FieldAsOf = "valid_from <= @as_of AND (valid_to IS NULL OR valid_to >= @as_of)";
    private const string CurrentAlias = "valid_to IS NULL";
    private const string AliasAsOf =
        "(valid_from IS NULL OR valid_from <= @as_of) AND (valid_to IS NULL OR valid_to >= @as_of)";

    public async Task<InstrumentView?> FindByIdAsync(Guid instrumentId, DateOnly? asOf, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await LoadAsync(connection, instrumentId, asOf, cancellationToken);
    }

    public async Task<IReadOnlyList<InstrumentView>> FindByAliasAsync(
        IdentifierType idType,
        string idValue,
        DateOnly? asOf,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var instrumentIds = await InstrumentsWithAliasAsync(connection, idType, idValue, asOf, cancellationToken);

        var views = new List<InstrumentView>();
        foreach (var instrumentId in instrumentIds)
        {
            var view = await LoadAsync(connection, instrumentId, asOf, cancellationToken);
            if (view is not null)
                views.Add(view);
        }

        return views;
    }

    private static async Task<InstrumentView?> LoadAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        DateOnly? asOf,
        CancellationToken cancellationToken)
    {
        var header = await LoadHeaderAsync(connection, instrumentId, cancellationToken);
        if (header is null)
            return null;

        var fields = await LoadFieldsAsync(connection, instrumentId, asOf, cancellationToken);
        // Antes de o instrumento existir no mercado não há visão a devolver.
        if (asOf is not null && fields.Count == 0)
            return null;

        var aliases = await LoadAliasesAsync(connection, instrumentId, asOf, cancellationToken);
        return new InstrumentView(
            instrumentId,
            header.Kind,
            header.Status,
            header.Version,
            asOf,
            header.Status == nameof(InstrumentStatus.Pending),
            header.HeldPaths,
            fields,
            aliases);
    }

    private static async Task<IReadOnlyList<Guid>> InstrumentsWithAliasAsync(
        NpgsqlConnection connection,
        IdentifierType idType,
        string idValue,
        DateOnly? asOf,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT DISTINCT instrument_id
            FROM instrument_read_alias
            WHERE id_type = @id_type
              AND id_value = @id_value
              AND {(asOf is null ? CurrentAlias : AliasAsOf)}
            ORDER BY instrument_id
            """,
            connection);
        command.Parameters.AddWithValue("id_type", idType.ToString());
        command.Parameters.AddWithValue("id_value", idValue);
        AddAsOf(command, asOf);

        var instrumentIds = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            instrumentIds.Add(reader.GetGuid(0));

        return instrumentIds;
    }

    private static async Task<ReadHeader?> LoadHeaderAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT kind, status, version, held_paths
            FROM instrument_read
            WHERE instrument_id = @instrument_id
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new ReadHeader(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(2),
            reader.GetFieldValue<string[]>(3));
    }

    private static async Task<IReadOnlyDictionary<string, JsonElement>> LoadFieldsAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        DateOnly? asOf,
        CancellationToken cancellationToken)
    {
        // Duas linhas podem cobrir a mesma data quando uma correção chega depois. Vale a mais recente no sistema.
        await using var command = new NpgsqlCommand(
            $"""
            SELECT DISTINCT ON (path) path, value::text
            FROM instrument_read_field
            WHERE instrument_id = @instrument_id
              AND {(asOf is null ? CurrentField : FieldAsOf)}
            ORDER BY path, recorded_at DESC
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        AddAsOf(command, asOf);

        var fields = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            using var document = JsonDocument.Parse(reader.GetString(1));
            fields[reader.GetString(0)] = document.RootElement.Clone();
        }

        return fields;
    }

    private static async Task<IReadOnlyList<AliasView>> LoadAliasesAsync(
        NpgsqlConnection connection,
        Guid instrumentId,
        DateOnly? asOf,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT id_type, id_value, source_system
            FROM instrument_read_alias
            WHERE instrument_id = @instrument_id
              AND {(asOf is null ? CurrentAlias : AliasAsOf)}
            ORDER BY id_type, id_value
            """,
            connection);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        AddAsOf(command, asOf);

        var aliases = new List<AliasView>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            aliases.Add(new AliasView(reader.GetString(0), reader.GetString(1), reader.GetString(2)));

        return aliases;
    }

    private static void AddAsOf(NpgsqlCommand command, DateOnly? asOf)
    {
        if (asOf is not null)
            command.Parameters.Add(new NpgsqlParameter("as_of", NpgsqlDbType.Date) { Value = asOf.Value });
    }

    private sealed record ReadHeader(string Kind, string Status, long Version, IReadOnlyList<string> HeldPaths);
}
