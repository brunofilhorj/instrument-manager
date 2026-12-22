using Npgsql;

namespace InstrumentManager.Normalizer.Pipeline;

internal static class ItemErrors
{
    /// <summary>
    /// A value PostgreSQL refuses (classes 22 and 23) is an error of the item. A unique violation is a race, so it is
    /// worth trying again.
    /// </summary>
    public static bool IsRefusedData(PostgresException exception) =>
        exception.SqlState != PostgresErrorCodes.UniqueViolation
        && (exception.SqlState.StartsWith("22", StringComparison.Ordinal)
            || exception.SqlState.StartsWith("23", StringComparison.Ordinal));
}
