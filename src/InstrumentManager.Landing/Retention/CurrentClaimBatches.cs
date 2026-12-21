using Npgsql;

namespace InstrumentManager.Landing.Retention;

/// <summary>
/// Lotes apontados pelo claim vencedor de um <c>ResolvedField</c> vigente.
/// Sem o schema do Master, nenhum lote está referenciado.
/// </summary>
public sealed class CurrentClaimBatches(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlySet<string>> ListAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (!await TablesExistAsync(connection, cancellationToken))
            return new HashSet<string>(StringComparer.Ordinal);

        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT c.batch_id
            FROM resolved_field rf
            INNER JOIN claim c ON c.claim_id = rf.winning_claim_id
            WHERE rf.valid_to IS NULL
              AND c.batch_id IS NOT NULL
            """,
            connection);

        var batchIds = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            batchIds.Add(reader.GetString(0));

        return batchIds;
    }

    private static async Task<bool> TablesExistAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT to_regclass('claim') IS NOT NULL AND to_regclass('resolved_field') IS NOT NULL",
            connection);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }
}
