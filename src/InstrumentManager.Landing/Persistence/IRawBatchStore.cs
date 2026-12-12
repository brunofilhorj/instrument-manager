namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Índice dos lotes brutos. A linha guarda fonte, formato, hash e BatchId;
/// não guarda o payload.
/// </summary>
public interface IRawBatchStore
{
    /// <summary>
    /// Insere o lote. Repetir o mesmo BatchId com os mesmos metadados devolve a linha existente.
    /// </summary>
    Task<RawBatch> SaveAsync(RawBatch batch, CancellationToken cancellationToken);

    Task<RawBatch?> FindAsync(string batchId, CancellationToken cancellationToken);
}
