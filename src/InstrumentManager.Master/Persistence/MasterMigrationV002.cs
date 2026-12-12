namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Uma observação da mesma fonte não entra duas vezes. Reprocessar o candidato reutiliza o claim.
/// </summary>
public static class MasterMigrationV002
{
    public const int Version = 2;

    public const string Name = "claim_observation";

    public static string Up { get; } =
        """
        CREATE UNIQUE INDEX ux_claim_observation_open
            ON claim (instrument_id, path, source_id, observed_at, value)
            WHERE valid_from IS NULL;

        CREATE UNIQUE INDEX ux_claim_observation_dated
            ON claim (instrument_id, path, source_id, observed_at, valid_from, value)
            WHERE valid_from IS NOT NULL;
        """;
}
