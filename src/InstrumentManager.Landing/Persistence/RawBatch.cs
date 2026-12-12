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
        DateTimeOffset recordedAt)
    {
        BatchId = Required(batchId, nameof(batchId));
        SourceId = Required(sourceId, nameof(sourceId));
        Format = Required(format, nameof(format));
        Hash = ContentHash.Normalize(hash);
        ObjectUri = Required(objectUri, nameof(objectUri));
        if (size < 0)
            throw new ArgumentOutOfRangeException(nameof(size), "Tamanho negativo.");

        Size = size;
        RecordedAt = recordedAt;
    }

    public string BatchId { get; }

    public string SourceId { get; }

    public string Format { get; }

    public string Hash { get; }

    public string ObjectUri { get; }

    public long Size { get; }

    public DateTimeOffset RecordedAt { get; }

    private static string Required(string value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{name} vazio.", name)
            : value.Trim();
}
