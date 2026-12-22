using Npgsql;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>Outcome of a recorded failure. <see cref="NextAttemptAt"/> is null when the batch went to quarantine.</summary>
public sealed record BatchFailure(int Attempts, DateTimeOffset? NextAttemptAt)
{
    public bool Quarantined => NextAttemptAt is null;
}

/// <summary>Batches waiting for a new attempt and batches in quarantine.</summary>
public sealed record BatchBacklog(long Retrying, long Quarantined);

/// <summary>
/// Failed attempts of each batch, in <c>normalizer_attempt</c>. The row only exists while the batch is failing:
/// a successful ack or a manual retry removes it.
/// </summary>
public sealed class BatchAttempts(NpgsqlDataSource dataSource, BatchRetryOptions options, TimeProvider time)
{
    public async Task<BatchFailure> RecordFailureAsync(
        string batchId,
        Exception error,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);
        ArgumentNullException.ThrowIfNull(error);

        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        int attempts;
        await using (var increment = new NpgsqlCommand(
            """
            INSERT INTO normalizer_attempt (batch_id, attempts, last_attempt_at, last_error)
            VALUES (@batch_id, 1, @now, @error)
            ON CONFLICT (batch_id) DO UPDATE
            SET attempts = normalizer_attempt.attempts + 1,
                last_attempt_at = excluded.last_attempt_at,
                last_error = excluded.last_error
            RETURNING attempts
            """,
            connection,
            transaction))
        {
            increment.Parameters.AddWithValue("batch_id", batchId);
            increment.Parameters.AddWithValue("now", now);
            increment.Parameters.AddWithValue("error", ErrorText(error));
            attempts = (int)(await increment.ExecuteScalarAsync(cancellationToken))!;
        }

        var nextAttemptAt = now + options.DelayAfter(attempts);
        await using (var schedule = new NpgsqlCommand(
            "UPDATE normalizer_attempt SET next_attempt_at = @next_attempt_at WHERE batch_id = @batch_id",
            connection,
            transaction))
        {
            schedule.Parameters.AddWithValue("batch_id", batchId);
            schedule.Parameters.Add(new NpgsqlParameter<DateTimeOffset?>("next_attempt_at", nextAttemptAt));
            await schedule.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new BatchFailure(attempts, nextAttemptAt);
    }

    /// <summary>
    /// Returns a failing batch to the queue with its attempts cleared, whether it is waiting or in quarantine.
    /// False when the batch is not failing or its raw row no longer exists.
    /// </summary>
    public async Task<bool> RetryAsync(string batchId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);

        await using var command = dataSource.CreateCommand(
            """
            DELETE FROM normalizer_attempt a
            WHERE a.batch_id = @batch_id
              AND EXISTS (SELECT 1 FROM raw_batches b WHERE b.batch_id = a.batch_id)
            """);
        command.Parameters.AddWithValue("batch_id", batchId);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    /// <summary>Ignores batches the Landing retention has already purged: nothing can be done about them.</summary>
    public async Task<BatchBacklog> BacklogAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT count(*) FILTER (WHERE a.next_attempt_at IS NOT NULL),
                   count(*) FILTER (WHERE a.next_attempt_at IS NULL)
            FROM normalizer_attempt a
            INNER JOIN raw_batches b ON b.batch_id = a.batch_id
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new BatchBacklog(reader.GetInt64(0), reader.GetInt64(1));
    }

    // PostgreSQL text does not accept NUL, and the message may echo source data.
    private static string ErrorText(Exception error) =>
        $"{error.GetType().Name}: {error.Message}".Replace("\0", "", StringComparison.Ordinal);
}
