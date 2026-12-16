using System.Text.Json;
using InstrumentManager.Contracts;
using Npgsql;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Consome <c>instrument.candidate</c> da tabela <c>candidate_inbox</c>, gravada pelo Normalizer em outro processo.
/// Cada item aplicado é marcado com <c>processed_at</c>; um item que falha fica para o ciclo seguinte
/// sem travar os demais. <c>SKIP LOCKED</c> deixa mais de uma réplica do Master drenar ao mesmo tempo.
/// </summary>
public sealed class CandidateInbox(
    NpgsqlDataSource dataSource,
    CandidateApplier applier,
    TimeProvider time,
    ILogger<CandidateInbox> logger)
{
    public const int BatchSize = 100;

    public async Task<CandidateInboxDrain> DrainAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var pending = await LockPendingAsync(connection, transaction, cancellationToken);

        var processed = new List<string>(pending.Count);
        foreach (var item in pending)
        {
            if (await TryApplyAsync(item, cancellationToken))
                processed.Add(item.EventId);
        }

        await MarkProcessedAsync(connection, transaction, processed, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CandidateInboxDrain(processed.Count, pending.Count - processed.Count);
    }

    private async Task<bool> TryApplyAsync(PendingCandidate item, CancellationToken cancellationToken)
    {
        try
        {
            var candidate = JsonSerializer.Deserialize<EventEnvelope<InstrumentCandidate>>(item.Envelope)
                ?? throw new InvalidOperationException("Envelope vazio.");

            // Sem InstrumentId é pendência de fonte que não cria instrumento. Ela já ficou em
            // pending_references no Normalizer; o Master não tem o que aplicar.
            if (!string.IsNullOrWhiteSpace(candidate.Data.InstrumentId))
                await applier.ApplyAsync(candidate, cancellationToken);

            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Master failed to apply candidate {EventId}; it stays in the inbox.", item.EventId);
            return false;
        }
    }

    private static async Task<IReadOnlyList<PendingCandidate>> LockPendingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT event_id, envelope::text
            FROM candidate_inbox
            WHERE processed_at IS NULL
            ORDER BY enqueued_at, event_id
            LIMIT @batch_size
            FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("batch_size", BatchSize);

        var pending = new List<PendingCandidate>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            pending.Add(new PendingCandidate(reader.GetString(0), reader.GetString(1)));

        return pending;
    }

    private async Task MarkProcessedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyList<string> eventIds,
        CancellationToken cancellationToken)
    {
        if (eventIds.Count == 0)
            return;

        await using var command = new NpgsqlCommand(
            """
            UPDATE candidate_inbox
            SET processed_at = @processed_at
            WHERE event_id = ANY(@event_ids)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("processed_at", time.GetUtcNow());
        command.Parameters.Add(new NpgsqlParameter("event_ids", eventIds.ToArray()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private sealed record PendingCandidate(string EventId, string Envelope);
}

/// <summary>
/// Resultado de uma drenagem da inbox: aplicados (inclusive pendências sem instrumento) e que falharam.
/// </summary>
public sealed record CandidateInboxDrain(int Processed, int Failed);
