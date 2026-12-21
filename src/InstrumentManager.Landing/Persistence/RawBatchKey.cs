namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Chave estável do lote: o offset externo do <c>BatchId</c> (nome do arquivo, quando a entrada é por diretório).
/// Sem offset, o próprio <c>BatchId</c> é a chave.
/// </summary>
public static class RawBatchKey
{
    public static string FromBatchId(string batchId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);

        var separator = batchId.IndexOf(':');
        return separator < 0 ? batchId : batchId[(separator + 1)..];
    }
}
