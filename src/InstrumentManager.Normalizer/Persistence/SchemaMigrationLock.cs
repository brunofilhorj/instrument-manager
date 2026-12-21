using Npgsql;

namespace InstrumentManager.Normalizer.Persistence;

/// <summary>
/// Serializes schema migration for one journal. The lock lasts until the transaction ends.
/// </summary>
internal static class SchemaMigrationLock
{
    public static async Task AcquireAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string journal,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@journal, 0))",
            connection,
            transaction);
        command.Parameters.AddWithValue("journal", journal);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
