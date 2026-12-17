namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Retenção dos lotes de uma fonte no Landing, em dias, separando lote que mudou o hash cadastral
/// do que não mudou. Zero desliga a limpeza e guarda tudo, como na Fase 0.
/// </summary>
public sealed record SourceRetention
{
    public SourceRetention(string sourceId, int batchWithCadastralChangeDays, int batchWithoutCadastralChangeDays)
    {
        SourceId = Guard.NotBlank(sourceId, nameof(sourceId));
        BatchWithCadastralChangeDays = RetentionDays.NonNegative(batchWithCadastralChangeDays, nameof(batchWithCadastralChangeDays));
        BatchWithoutCadastralChangeDays = RetentionDays.NonNegative(batchWithoutCadastralChangeDays, nameof(batchWithoutCadastralChangeDays));
    }

    public string SourceId { get; }

    public int BatchWithCadastralChangeDays { get; }

    public int BatchWithoutCadastralChangeDays { get; }

    public static SourceRetention KeepAll(string sourceId) => new(sourceId, RetentionDays.KeepAll, RetentionDays.KeepAll);
}
