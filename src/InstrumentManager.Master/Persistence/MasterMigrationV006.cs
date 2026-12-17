namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Recálculo por mudança da política de campo (decisão 14 do design da Fase 1), retomável: uma linha por versão
/// pedida, com a política aplicada, a base de comparação (a última política aplicada por inteiro) e o último
/// instrumento recalculado. Só um recálculo fica <c>Running</c> por vez; uma versão nova encerra o anterior
/// como <c>Superseded</c> e herda a base dele.
/// </summary>
public static class MasterMigrationV006
{
    public const int Version = 6;

    public const string Name = "field_policy_recalculation";

    public static string Up { get; } =
        """
        CREATE TABLE field_policy_recalculation (
            policy_version integer PRIMARY KEY,
            policy jsonb NOT NULL,
            baseline jsonb NOT NULL,
            status text NOT NULL,
            last_instrument_id uuid NULL,
            requested_at timestamptz NOT NULL,
            finished_at timestamptz NULL,
            CONSTRAINT ck_field_policy_recalculation_status CHECK (
                status IN ('Running', 'Completed', 'Superseded')),
            CONSTRAINT ck_field_policy_recalculation_finished CHECK (
                (status = 'Running') = (finished_at IS NULL))
        );

        CREATE UNIQUE INDEX ux_field_policy_recalculation_running
            ON field_policy_recalculation ((status))
            WHERE status = 'Running';
        """;
}
