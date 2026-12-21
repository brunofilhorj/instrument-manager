namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Hash cadastral do lote e se ele mudou em relação ao último da mesma chave.
/// Lotes gravados antes desta versão ficam com as colunas nulas.
/// </summary>
public static class LandingMigrationV002
{
    public const int Version = 2;

    public const string Name = "cadastral_change";

    public static string Up { get; } =
        """
        ALTER TABLE raw_batches
            ADD COLUMN cadastral_hash text NULL,
            ADD COLUMN cadastral_change boolean NULL;

        ALTER TABLE raw_batches
            ADD CONSTRAINT ck_raw_batches_cadastral_hash CHECK (
                cadastral_hash IS NULL OR cadastral_hash ~ '^[0-9a-f]{64}$');
        """;
}
