namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Liga cada claim ao lote do Landing que o trouxe. Com isso a trilha de auditoria
/// (payload bruto → claim → evento) não depende da inbox de candidates.
/// Claims gravados antes desta versão ficam com <c>batch_id</c> nulo.
/// </summary>
public static class MasterMigrationV005
{
    public const int Version = 5;

    public const string Name = "claim_batch_id";

    public static string Up { get; } =
        """
        ALTER TABLE claim ADD COLUMN batch_id text NULL;
        ALTER TABLE claim ADD CONSTRAINT ck_claim_batch_id CHECK (
            batch_id IS NULL OR length(btrim(batch_id)) > 0);
        """;
}
