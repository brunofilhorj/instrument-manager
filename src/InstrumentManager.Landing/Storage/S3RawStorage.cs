namespace InstrumentManager.Landing.Storage;

/// <summary>
/// Endereça o objeto como s3://bucket/hash. A Fase 0 não chama a AWS:
/// leitura e gravação falham até o adaptador do SDK existir.
/// </summary>
public sealed class S3RawStorage : IRawStorage
{
    public S3RawStorage(string bucket)
    {
        if (string.IsNullOrWhiteSpace(bucket))
            throw new ArgumentException("Bucket vazio.", nameof(bucket));

        Bucket = bucket.Trim().Trim('/');
    }

    public string Bucket { get; }

    public string ObjectUri(string hash) => $"s3://{Bucket}/{ContentHash.Normalize(hash)}";

    public Task<RawObject> PutAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = ContentHash.Sha256Hex(content.Span);
        throw NotWired();
    }

    public Task<ReadOnlyMemory<byte>> GetAsync(string objectUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = HashFromUri(objectUri);
        throw NotWired();
    }

    public Task DeleteAsync(string objectUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = HashFromUri(objectUri);
        throw NotWired();
    }

    private string HashFromUri(string objectUri)
    {
        var prefix = $"s3://{Bucket}/";
        if (string.IsNullOrWhiteSpace(objectUri) || !objectUri.StartsWith(prefix, StringComparison.Ordinal))
            throw new ArgumentException("URI fora do bucket.", nameof(objectUri));

        return ContentHash.Normalize(objectUri[prefix.Length..]);
    }

    private static NotSupportedException NotWired() =>
        new("O armazenamento S3 da Fase 0 só endereça o objeto; o upload ainda não está ligado.");
}
