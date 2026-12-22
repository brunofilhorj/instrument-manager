namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Lote que o Landing já gravou. A inbox do Normalizer lê esta linha e o objeto.
/// <see cref="TraceParent"/> é o contexto do span do Landing, de onde a normalização continua o trace do lote.
/// </summary>
public sealed record StoredBatch(
    string BatchId,
    string SourceId,
    string Format,
    string Hash,
    string ObjectUri,
    long Size,
    DateTimeOffset RecordedAt,
    string? TraceParent = null);
