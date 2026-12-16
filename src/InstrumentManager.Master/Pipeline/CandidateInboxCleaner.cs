using Npgsql;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Apaga da <c>candidate_inbox</c> os itens aplicados há mais tempo que a retenção.
/// Itens ainda não aplicados nunca são apagados.
/// </summary>
public sealed class CandidateInboxCleaner(
    NpgsqlDataSource dataSource,
    CandidateInboxRetention retention,
    TimeProvider time)
{
    public async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        if (!retention.IsEnabled)
            return 0;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            DELETE FROM candidate_inbox
            WHERE processed_at IS NOT NULL AND processed_at < @cutoff
            """,
            connection);
        command.Parameters.AddWithValue("cutoff", time.GetUtcNow().AddDays(-retention.Days));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
