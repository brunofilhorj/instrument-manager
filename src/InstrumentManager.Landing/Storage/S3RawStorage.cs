using System.Net;
using Amazon.S3;
using Amazon.S3.Model;

namespace InstrumentManager.Landing.Storage;

/// <summary>
/// Grava o payload no S3 como <c>s3://bucket/hash</c>, com o mesmo comportamento do disco:
/// o objeto não é reescrito e a leitura confere o conteúdo com o hash.
/// </summary>
public sealed class S3RawStorage : IRawStorage
{
    private const int MaxPutAttempts = 3;

    private readonly IAmazonS3 _client;

    public S3RawStorage(IAmazonS3 client, string bucket)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (string.IsNullOrWhiteSpace(bucket))
            throw new ArgumentException("Bucket vazio.", nameof(bucket));

        _client = client;
        Bucket = bucket.Trim();
        if (Bucket.Contains('/', StringComparison.Ordinal))
            throw new ArgumentException("Informe só o nome do bucket, sem s3:// nem prefixo.", nameof(bucket));
    }

    public string Bucket { get; }

    public string ObjectUri(string hash) => $"s3://{Bucket}/{ContentHash.Normalize(hash)}";

    public async Task<RawObject> PutAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var hash = ContentHash.Sha256Hex(content.Span);
        var stored = new RawObject(ObjectUri(hash), hash, content.Length);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await PutIfAbsentAsync(hash, content, cancellationToken);
                return stored;
            }
            catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                // O objeto já existe. Falta conferir os bytes, como o disco faz.
            }
            catch (AmazonS3Exception exception)
                when (exception.StatusCode == HttpStatusCode.Conflict && attempt < MaxPutAttempts)
            {
                // Outra gravação ou limpeza do mesmo hash está em curso: o S3 pede para repetir.
                continue;
            }

            try
            {
                await GetAsync(stored.ObjectUri, cancellationToken);
                return stored;
            }
            catch (FileNotFoundException) when (attempt < MaxPutAttempts)
            {
                // A retenção apagou o objeto entre a gravação recusada e a leitura.
            }
        }
    }

    public async Task<ReadOnlyMemory<byte>> GetAsync(string objectUri, CancellationToken cancellationToken)
    {
        var hash = HashFromUri(objectUri);
        var bytes = await ReadAsync(objectUri, hash, cancellationToken);
        if (!string.Equals(ContentHash.Sha256Hex(bytes), hash, StringComparison.Ordinal))
            throw new InvalidOperationException($"O objeto {objectUri} não confere com o hash do conteúdo.");

        return bytes;
    }

    public Task DeleteAsync(string objectUri, CancellationToken cancellationToken) =>
        _client.DeleteObjectAsync(
            new DeleteObjectRequest { BucketName = Bucket, Key = HashFromUri(objectUri) },
            cancellationToken);

    private async Task PutIfAbsentAsync(string hash, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        using var body = new MemoryStream(content.ToArray(), writable: false);
        await _client.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = Bucket,
                Key = hash,
                InputStream = body,
                IfNoneMatch = "*",
                // O S3 recusa a gravação se os bytes que chegaram não baterem com o hash.
                ChecksumSHA256 = Convert.ToBase64String(Convert.FromHexString(hash)),
            },
            cancellationToken);
    }

    private async Task<byte[]> ReadAsync(string objectUri, string hash, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _client.GetObjectAsync(
                new GetObjectRequest { BucketName = Bucket, Key = hash },
                cancellationToken);
            using var buffer = new MemoryStream();
            await response.ResponseStream.CopyToAsync(buffer, cancellationToken);
            return buffer.ToArray();
        }
        catch (NoSuchKeyException exception)
        {
            throw new FileNotFoundException($"O objeto {objectUri} não existe.", objectUri, exception);
        }
    }

    private string HashFromUri(string objectUri)
    {
        var prefix = $"s3://{Bucket}/";
        if (string.IsNullOrWhiteSpace(objectUri) || !objectUri.StartsWith(prefix, StringComparison.Ordinal))
            throw new ArgumentException("URI fora do bucket.", nameof(objectUri));

        return ContentHash.Normalize(objectUri[prefix.Length..]);
    }
}
