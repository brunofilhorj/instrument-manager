using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using Npgsql;

namespace InstrumentManager.Normalizer.Outbox;

/// <summary>
/// Queues <c>enrichment.received</c> in the <c>normalizer_outbox</c>. The id comes from the batch and the position of
/// the item in it, so a batch that runs again does not queue the item twice.
/// </summary>
public sealed class EnrichmentOutbox(NpgsqlDataSource dataSource, TimeProvider time)
{
    // Changing it changes every id and breaks the deduplication.
    private static readonly Guid Namespace = new("0193f1c4-7a2b-7c35-8e61-4d0b9a7f2e18");

    public async Task EnqueueAsync(string batchId, string item, EnrichmentReceived received, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(item);
        ArgumentNullException.ThrowIfNull(received);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await IdentityOutboxSql.InsertAsync(
            connection,
            transaction,
            EventTypes.EnrichmentReceived,
            $"{received.SourceId}:{received.Type}:{received.ItemKey}",
            time.GetUtcNow(),
            batchId,
            received,
            cancellationToken,
            NameBasedEventId.Create(Namespace, $"{batchId}\n{item}"));
        await transaction.CommitAsync(cancellationToken);
    }
}
