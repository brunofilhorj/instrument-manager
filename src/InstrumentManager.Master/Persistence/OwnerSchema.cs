using InstrumentManager.Landing.Persistence;
using InstrumentManager.Normalizer.Persistence;
using Npgsql;

namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Identity, Normalizer and Landing journals belong to those hosts. The Master only reads the versions.
/// </summary>
internal static class OwnerSchema
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    public static async Task WaitAsync(
        NpgsqlDataSource dataSource,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var missing = await MissingAsync(dataSource, cancellationToken);
            if (missing is null)
                return;

            logger.LogInformation("Master waits for owner schemas: {Missing}.", missing);
            await Task.Delay(PollInterval, cancellationToken);
        }
    }

    public static async Task RequireAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        var missing = await MissingAsync(dataSource, cancellationToken);
        if (missing is not null)
            throw new InvalidOperationException(
                $"Owner schemas are behind ({missing}). Start Landing and Normalizer before reproject.");
    }

    private static async Task<string?> MissingAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var landing = await LandingVersionAsync(connection, cancellationToken);
        var identity = await SchemaJournal.IdentityVersionAsync(connection, cancellationToken);
        var normalizer = await SchemaJournal.NormalizerVersionAsync(connection, cancellationToken);

        var missing = new List<string>();
        if (landing < LandingSchema.CurrentVersion)
            missing.Add($"{LandingSchema.JournalTable} {landing}/{LandingSchema.CurrentVersion}");
        if (identity < IdentitySchema.CurrentVersion)
            missing.Add($"{SchemaJournal.Identity} {identity}/{IdentitySchema.CurrentVersion}");
        if (normalizer < NormalizerSchema.CurrentVersion)
            missing.Add($"{SchemaJournal.Normalizer} {normalizer}/{NormalizerSchema.CurrentVersion}");

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    private static async Task<int> LandingVersionAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var exists = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", connection);
        exists.Parameters.AddWithValue("table", "public." + LandingSchema.JournalTable);
        if (await exists.ExecuteScalarAsync(cancellationToken) is not true)
            return 0;

        await using var version = new NpgsqlCommand(
            "SELECT COALESCE(MAX(version), 0) FROM landing_schema_migrations",
            connection);
        var scalar = await version.ExecuteScalarAsync(cancellationToken);
        return scalar is int current ? current : Convert.ToInt32(scalar);
    }
}
