using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;
using Npgsql;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Apaga da <c>outbox</c> as mensagens já publicadas há mais tempo que <see cref="RetentionPolicy.OutboxDays"/>.
/// Pendente nunca sai. Zero guarda tudo.
/// </summary>
public sealed class OutboxCleaner(
    NpgsqlDataSource dataSource,
    IRegistryConfig<RetentionPolicy> retention,
    TimeProvider time)
{
    public async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        var days = retention.Current.OutboxDays;
        if (days == 0)
            return 0;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            DELETE FROM outbox
            WHERE published_at IS NOT NULL AND published_at < @cutoff
            """,
            connection);
        command.Parameters.AddWithValue("cutoff", time.GetUtcNow().AddDays(-days));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
