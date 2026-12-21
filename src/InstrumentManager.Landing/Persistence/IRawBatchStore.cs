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

    /// <summary>
    /// Hash cadastral do último lote da mesma fonte e chave, excluindo <paramref name="excludeBatchId"/>.
    /// Nulo quando não há lote anterior ou o anterior ainda não tem hash.
    /// </summary>
    Task<string?> FindLatestCadastralHashAsync(
        string sourceId,
        string batchKey,
        string excludeBatchId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<RawBatch>> ListAsync(CancellationToken cancellationToken);

    Task DeleteAsync(string batchId, CancellationToken cancellationToken);

    Task<int> CountByHashAsync(string contentHash, CancellationToken cancellationToken);
}
