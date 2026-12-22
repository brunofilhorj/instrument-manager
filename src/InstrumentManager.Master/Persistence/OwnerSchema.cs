using InstrumentManager.Landing.Persistence;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Persistence;
using Npgsql;

namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Identity, Normalizer and Landing journals belong to those hosts. The Master only reads the versions:
/// it waits for an owner that is behind and fails with <see cref="SchemaDriftException"/> when one has drifted.
/// </summary>
internal static class OwnerSchema
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    private static readonly SchemaRunner[] Owners =
        [LandingSchema.Runner, IdentitySchema.Runner, NormalizerSchema.Runner];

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
        var missing = new List<string>();
        foreach (var owner in Owners)
        {
            var applied = await owner.AppliedVersionAsync(connection, cancellationToken);
            if (applied < owner.CurrentVersion)
                missing.Add($"{owner.Journal} {applied}/{owner.CurrentVersion}");
        }

        return missing.Count == 0 ? null : string.Join(", ", missing);
    }
}
