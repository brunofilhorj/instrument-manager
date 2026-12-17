using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using Npgsql;

namespace InstrumentManager.Master.ReadModel;

/// <summary>
/// Monta o <see cref="InstrumentState"/> a partir do modelo de leitura (<c>instrument_read*</c>), com a visão vigente:
/// o mesmo registro que a Query API devolve sem <c>asOf</c>.
/// </summary>
public sealed class InstrumentStateReader
{
    public async Task<InstrumentState?> LoadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        var header = await LoadHeaderAsync(connection, transaction, instrumentId, cancellationToken);
        if (header is null)
            return null;

        return new InstrumentState(
            instrumentId.ToString(),
            header.Kind,
            header.Status,
            header.Version,
            header.Status == nameof(InstrumentStatus.Pending),
            header.HeldPaths,
            await LoadFieldsAsync(connection, transaction, instrumentId, cancellationToken),
            await LoadAliasesAsync(connection, transaction, instrumentId, cancellationToken));
    }

    private static async Task<StateHeader?> LoadHeaderAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT kind, status, version, held_paths
            FROM instrument_read
            WHERE instrument_id = @instrument_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new StateHeader(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(2),
            reader.GetFieldValue<string[]>(3));
    }

    private static async Task<IReadOnlyList<InstrumentStateField>> LoadFieldsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        // Duas linhas vigentes no mesmo caminho só aparecem com correção posterior. Vale a mais recente no sistema,
        // como na Query API.
        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT ON (path) path, value::text
            FROM instrument_read_field
            WHERE instrument_id = @instrument_id AND valid_to IS NULL
            ORDER BY path, recorded_at DESC
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);

        var fields = new List<InstrumentStateField>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            using var value = JsonDocument.Parse(reader.GetString(1));
            fields.Add(new InstrumentStateField(reader.GetString(0), value.RootElement.Clone()));
        }

        return fields;
    }

    private static async Task<IReadOnlyList<InstrumentStateAlias>> LoadAliasesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id_type, id_value, source_system
            FROM instrument_read_alias
            WHERE instrument_id = @instrument_id AND valid_to IS NULL
            ORDER BY id_type, id_value
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);

        var aliases = new List<InstrumentStateAlias>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            aliases.Add(new InstrumentStateAlias(reader.GetString(0), reader.GetString(1), reader.GetString(2)));

        return aliases;
    }

    private sealed record StateHeader(string Kind, string Status, long Version, IReadOnlyList<string> HeldPaths);
}
