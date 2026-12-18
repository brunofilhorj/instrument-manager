using Npgsql;

namespace InstrumentManager.Quality.Persistence;

/// <summary>
/// Deduplicação do consumidor de <c>im.dq.v1</c> por <c>EventId</c>. A inserção entra na mesma transação do efeito.
/// </summary>
internal static class ConsumedEventSql
{
    public static async Task<bool> TryBeginAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string eventId,
        string eventType,
        DateTimeOffset consumedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO quality_consumed_event (event_id, event_type, consumed_at)
            VALUES (@eventId, @eventType, @consumedAt)
            ON CONFLICT (event_id) DO NOTHING
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("eventId", eventId);
        command.Parameters.AddWithValue("eventType", eventType);
        command.Parameters.AddWithValue("consumedAt", consumedAt);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }
}
