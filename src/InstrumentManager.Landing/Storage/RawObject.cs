namespace InstrumentManager.Landing.Storage;

/// <summary>
/// Objeto bruto já gravado. O URI aponta para o conteúdo endereçado pelo hash.
/// </summary>
public sealed record RawObject(string ObjectUri, string Hash, long Size);
