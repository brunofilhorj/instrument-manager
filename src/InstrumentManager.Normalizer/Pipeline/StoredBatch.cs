namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Lote que o Landing já gravou. A inbox do Normalizer lê esta linha e o objeto.
/// </summary>
public sealed record StoredBatch(
    string BatchId,
    string SourceId,
    string Format,
    string Hash,
    string ObjectUri,
    long Size,
    DateTimeOffset RecordedAt);
