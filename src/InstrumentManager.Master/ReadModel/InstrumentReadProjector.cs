using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Master.ReadModel;

/// <summary>
/// Reconstrói a projeção de leitura de um instrumento dentro da transação do Master.
/// A projeção é refeita por inteiro a cada chamada, então reprocessar não deixa resíduo.
/// </summary>
public sealed class InstrumentReadProjector
{
    public async Task ProjectAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ReadModelUpdate update,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);

        var previouslyHeld = await LoadHeldAsync(connection, transaction, update.InstrumentId, cancellationToken);
        var held = HeldFields.Next(previouslyHeld, update.Outcomes);
        await UpsertHeaderAsync(connection, transaction, update, held, cancellationToken);
        await ReplaceFieldsAsync(connection, transaction, update.InstrumentId, cancellationToken);
        await UpdateSummaryAsync(connection, transaction, update.InstrumentId, cancellationToken);
        await ReplaceAliasesAsync(connection, transaction, update.InstrumentId, cancellationToken);
    }

    private static async Task<IReadOnlyList<string>> LoadHeldAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT held_paths FROM instrument_read WHERE instrument_id = @instrument_id",
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return await command.ExecuteScalarAsync(cancellationToken) as string[] ?? [];
    }

    private static async Task UpsertHeaderAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ReadModelUpdate update,
        IReadOnlyList<string> held,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO instrument_read (instrument_id, kind, status, version, held_paths, projected_at)
            SELECT instrument_id, kind, status, @version, @held_paths, @projected_at
            FROM instrument
            WHERE instrument_id = @instrument_id
            ON CONFLICT (instrument_id) DO UPDATE
            SET kind = EXCLUDED.kind,
                status = EXCLUDED.status,
                version = EXCLUDED.version,
                held_paths = EXCLUDED.held_paths,
                projected_at = EXCLUDED.projected_at
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", update.InstrumentId);
        command.Parameters.AddWithValue("version", update.Version);
        command.Parameters.Add(new NpgsqlParameter("held_paths", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = held.ToArray(),
        });
        command.Parameters.AddWithValue("projected_at", update.ProjectedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ReplaceFieldsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            DELETE FROM instrument_read_field WHERE instrument_id = @instrument_id;

            INSERT INTO instrument_read_field (instrument_id, path, value, valid_from, valid_to, recorded_at)
            SELECT instrument_id, path, value, valid_from, valid_to, recorded_at
            FROM resolved_field
            WHERE instrument_id = @instrument_id;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Copia os campos vigentes do resumo para o cabeçalho; campo ausente limpa a coluna. O emissor de fundo listado
    /// é o próprio fundo. Data fora do formato fica nula no resumo, para não derrubar a transação do Master.
    /// </summary>
    private static async Task UpdateSummaryAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE instrument_read
            SET issuer_cnpj = summary.issuer_cnpj,
                issuer_name = summary.issuer_name,
                indexer = summary.indexer,
                maturity_date = CASE
                    WHEN summary.maturity_date ~ '^\d{4}-\d{2}-\d{2}$' AND pg_input_is_valid(summary.maturity_date, 'date')
                    THEN summary.maturity_date::date
                END
            FROM (
                SELECT COALESCE(
                           max(value) FILTER (WHERE path = 'issuer.cnpj'),
                           max(value) FILTER (WHERE path = 'fund.cnpj')) AS issuer_cnpj,
                       COALESCE(
                           max(value) FILTER (WHERE path = 'issuer.name'),
                           max(value) FILTER (WHERE path = 'fund.name')) AS issuer_name,
                       max(value) FILTER (WHERE path = 'fixedIncome.indexer') AS indexer,
                       max(value) FILTER (WHERE path = 'fixedIncome.maturityDate') AS maturity_date
                FROM (
                    SELECT DISTINCT ON (path) path, value #>> '{}' AS value
                    FROM instrument_read_field
                    WHERE instrument_id = @instrument_id
                      AND valid_to IS NULL
                    ORDER BY path, recorded_at DESC
                ) AS current_field
            ) AS summary
            WHERE instrument_id = @instrument_id
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ReplaceAliasesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            DELETE FROM instrument_read_alias WHERE instrument_id = @instrument_id;

            INSERT INTO instrument_read_alias (
                alias_id, instrument_id, id_type, id_value, source_system, valid_from, valid_to)
            SELECT alias_id, instrument_id, id_type, id_value, source_system, valid_from, valid_to
            FROM instrument_aliases
            WHERE instrument_id = @instrument_id;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
