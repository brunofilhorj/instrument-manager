using Npgsql;

namespace InstrumentManager.Quality.Persistence;

/// <summary>
/// Marca um evento de <c>im.dq.v1</c> como visto quando ele não muda issue nem relatório.
/// O <c>dq.resolved</c> que o próprio Quality publicou volta no tópico e para aqui.
/// </summary>
public sealed class ConsumedEventStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    public async Task AcknowledgeAsync(string eventId, string eventType, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ConsumedEventSql.TryBeginAsync(
            connection, transaction, eventId.Trim(), eventType.Trim(), clock.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
