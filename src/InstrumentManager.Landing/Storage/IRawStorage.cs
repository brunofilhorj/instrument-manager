namespace InstrumentManager.Landing.Storage;

/// <summary>
/// Porta do armazenamento imutável do payload bruto.
/// A implementação de dev grava em disco; a de S3 só endereça o objeto na Fase 0.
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
