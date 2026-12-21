using InstrumentManager.Quality.Persistence;
using Npgsql;

namespace InstrumentManager.Quality.Outbox;

/// <summary>
/// Publica as linhas pendentes da <c>quality_outbox</c> em ordem e marca <c>published_at</c> na mesma transação
/// que as travou. Se a publicação falhar no meio, nada é marcado e o lote sai de novo (ao menos uma vez).
/// </summary>
public sealed class OutboxDispatcher(NpgsqlDataSource dataSource, IOutboxPublisher publisher, TimeProvider clock)
{
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var pending = await OutboxSql.LockPendingAsync(connection, transaction, cancellationToken);

        foreach (var message in pending)
            await publisher.PublishAsync(message, cancellationToken);

        if (pending.Count > 0)
            await OutboxSql.MarkPublishedAsync(connection, transaction, pending, clock.GetUtcNow(), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return pending.Count;
    }
}
