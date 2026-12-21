using InstrumentManager.Landing.Storage;

namespace InstrumentManager.Landing.Persistence;

/// <summary>
/// Metadados de um lote bruto. Os bytes ficam no storage, nomeados pelo hash.
/// </summary>
public sealed record RawBatch
{
    public RawBatch(
        string batchId,
        string sourceId,
        string format,
        string hash,
        string objectUri,
        long size,
        DateTimeOffset recordedAt,
        string? cadastralHash = null,
        bool? cadastralChange = null)
    {
        BatchId = Required(batchId, nameof(batchId));
        SourceId = Required(sourceId, nameof(sourceId));
        Format = Required(format, nameof(format));
        Hash = ContentHash.Normalize(hash);
        ObjectUri = Required(objectUri, nameof(objectUri));
        if (size < 0)
            throw new ArgumentOutOfRangeException(nameof(size), "Tamanho negativo.");
        if (cadastralHash is not null && cadastralChange is null)
            throw new ArgumentException("Mudança cadastral ausente com hash cadastral.", nameof(cadastralChange));
        if (cadastralHash is null && cadastralChange is not null)
            throw new ArgumentException("Hash cadastral ausente com flag de mudança.", nameof(cadastralHash));

        Size = size;
        RecordedAt = recordedAt;
        CadastralHash = cadastralHash is null ? null : ContentHash.Normalize(cadastralHash);
        CadastralChange = cadastralChange;
    }

    public string BatchId { get; }

    public string SourceId { get; }

    public string Format { get; }

    public string Hash { get; }

    public string ObjectUri { get; }

    public long Size { get; }

    public DateTimeOffset RecordedAt { get; }

    /// <summary>Hash cadastral do payload. Nulo em lote antigo ou em fonte sem mapper de hash.</summary>
    public string? CadastralHash { get; }

    /// <summary>
    /// Verdadeiro quando o hash cadastral mudou em relação ao último lote da mesma chave.
    /// Nulo em lote antigo; a retenção trata nulo como mudança.
    /// </summary>
    public bool? CadastralChange { get; }

    private static string Required(string value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{name} vazio.", name)
            : value.Trim();
}
