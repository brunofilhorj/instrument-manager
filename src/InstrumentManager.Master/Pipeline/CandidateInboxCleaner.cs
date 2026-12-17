using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;
using Npgsql;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Apaga da <c>candidate_inbox</c> os itens aplicados há mais tempo que a retenção.
/// Itens ainda não aplicados nunca são apagados. O prazo é o <see cref="RetentionPolicy.CandidateInboxDays"/>
/// do Registry (padrão do código: 7 dias), lido a cada limpeza; zero desliga a limpeza e guarda tudo.
/// A inbox é transporte, não auditoria: o payload fica no Landing e o claim guarda o lote.
/// </summary>
public sealed class CandidateInboxCleaner(
    NpgsqlDataSource dataSource,
    IRegistryConfig<RetentionPolicy> retention,
    TimeProvider time)
{
    public async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        var days = retention.Current.CandidateInboxDays;
        if (days == 0)
            return 0;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            DELETE FROM candidate_inbox
            WHERE processed_at IS NOT NULL AND processed_at < @cutoff
            """,
            connection);
        command.Parameters.AddWithValue("cutoff", time.GetUtcNow().AddDays(-days));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
