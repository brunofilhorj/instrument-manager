namespace InstrumentManager.Landing.Storage;

/// <summary>
/// Porta do armazenamento imutável do payload bruto.
/// Em disco no ambiente local e no S3 na AWS, conforme a configuração (<see cref="RawStorageFactory"/>).
/// </summary>
public interface IRawStorage
{
    /// <summary>
    /// Grava o conteúdo se o hash ainda não existir.
    /// Repetir o mesmo conteúdo devolve o mesmo objeto, sem reescrever os bytes.
    /// </summary>
    Task<RawObject> PutAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    Task<ReadOnlyMemory<byte>> GetAsync(string objectUri, CancellationToken cancellationToken);

    /// <summary>
    /// Apaga o objeto. Ausente não é erro: a retenção pode repetir a limpeza.
    /// </summary>
    Task DeleteAsync(string objectUri, CancellationToken cancellationToken);
}
