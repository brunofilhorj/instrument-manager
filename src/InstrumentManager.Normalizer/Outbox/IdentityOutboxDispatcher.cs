using InstrumentManager.Telemetry;
using Npgsql;

namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Publica as linhas pendentes da <c>normalizer_outbox</c> e marca <c>published_at</c> na mesma transação
/// que as travou. Se a publicação falhar no meio, nada é marcado e o lote sai de novo.
/// Cada mensagem sai num span filho do <c>traceparent</c> gravado com ela.
/// </summary>
public sealed class IdentityOutboxDispatcher(NpgsqlDataSource dataSource, IIdentityOutboxPublisher publisher, TimeProvider clock)
{
    public async Task<int> DrainAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var pending = await IdentityOutboxSql.LockPendingAsync(connection, transaction, cancellationToken);

        foreach (var message in pending)
        {
            using var activity = PipelineTracing.StartStage(
                $"outbox {message.Type}", message.CorrelationId, message.TraceParent);
            await publisher.PublishAsync(message, cancellationToken);
        }

        if (pending.Count > 0)
            await IdentityOutboxSql.MarkPublishedAsync(connection, transaction, pending, clock.GetUtcNow(), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return pending.Count;
    }
}
