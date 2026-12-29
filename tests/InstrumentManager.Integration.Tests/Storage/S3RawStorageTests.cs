using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using InstrumentManager.Landing.Storage;

namespace InstrumentManager.Integration.Tests.Storage;

[Collection(S3Collection.Name)]
public sealed class S3RawStorageTests(S3Fixture s3) : IAsyncLifetime
{
    private readonly byte[] _content = "equities"u8.ToArray();
    private AmazonS3Client _client = null!;
    private string _bucket = string.Empty;

    public async Task InitializeAsync()
    {
        _client = new AmazonS3Client(s3.ClientConfig());
        _bucket = await s3.CreateBucketAsync();
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Put_names_the_object_by_hash_and_keeps_a_single_copy()
    {
        var storage = new S3RawStorage(_client, _bucket);

        var first = await storage.PutAsync(_content, CancellationToken.None);
        var written = await LastModifiedAsync(first.Hash);
        await Task.Delay(TimeSpan.FromSeconds(1.1));
        var second = await storage.PutAsync(_content, CancellationToken.None);

        Assert.Equal(first, second);
        Assert.Equal(ContentHash.Sha256Hex(_content), first.Hash);
        Assert.Equal(_content.Length, first.Size);
        Assert.Equal($"s3://{_bucket}/{first.Hash}", first.ObjectUri);
        Assert.Equal([first.Hash], await KeysAsync());
        Assert.Equal(written, await LastModifiedAsync(first.Hash));
        Assert.Equal(_content, (await storage.GetAsync(first.ObjectUri, CancellationToken.None)).ToArray());
    }

    [Fact]
    public async Task Different_payloads_land_in_different_objects()
    {
        var storage = new S3RawStorage(_client, _bucket);

        var equities = await storage.PutAsync(_content, CancellationToken.None);
        var cdb = await storage.PutAsync("cdb"u8.ToArray(), CancellationToken.None);

        Assert.NotEqual(equities.Hash, cdb.Hash);
        Assert.Equal(2, (await KeysAsync()).Count);
    }

    [Fact]
    public async Task Concurrent_puts_of_the_same_payload_all_succeed()
    {
        var storage = new S3RawStorage(_client, _bucket);

        var stored = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => storage.PutAsync(_content, CancellationToken.None)));

        Assert.Single(stored.Distinct());
        Assert.Equal([stored[0].Hash], await KeysAsync());
    }

    [Fact]
    public async Task Delete_removes_the_object_and_can_be_repeated()
    {
        var storage = new S3RawStorage(_client, _bucket);
        var stored = await storage.PutAsync(_content, CancellationToken.None);

        await storage.DeleteAsync(stored.ObjectUri, CancellationToken.None);
        await storage.DeleteAsync(stored.ObjectUri, CancellationToken.None);

        Assert.Empty(await KeysAsync());
        var missing = await Assert.ThrowsAsync<FileNotFoundException>(
            () => storage.GetAsync(stored.ObjectUri, CancellationToken.None));
        Assert.Contains(stored.ObjectUri, missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Object_with_other_bytes_is_refused_on_read_and_on_put()
    {
        var storage = new S3RawStorage(_client, _bucket);
        var hash = ContentHash.Sha256Hex(_content);
        await _client.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = hash, ContentBody = "tampered" });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.GetAsync(storage.ObjectUri(hash), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.PutAsync(_content, CancellationToken.None));
    }

    [Theory]
    [InlineData("s3://another-bucket/")]
    [InlineData("file:///data/raw/")]
    public async Task Uri_outside_the_bucket_is_refused(string prefix)
    {
        var storage = new S3RawStorage(_client, _bucket);
        var uri = prefix + ContentHash.Sha256Hex(_content);

        await Assert.ThrowsAsync<ArgumentException>(() => storage.GetAsync(uri, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.DeleteAsync(uri, CancellationToken.None));
    }

    [Fact]
    public async Task Put_is_repeated_when_s3_reports_a_concurrent_operation()
    {
        using var client = new ConflictingClient(s3.ClientConfig(), conflicts: 2);
        var storage = new S3RawStorage(client, _bucket);

        var stored = await storage.PutAsync(_content, CancellationToken.None);

        Assert.Equal(3, client.Puts);
        Assert.Equal(_content, (await storage.GetAsync(stored.ObjectUri, CancellationToken.None)).ToArray());
    }

    [Fact]
    public async Task Put_gives_up_when_the_conflict_persists()
    {
        using var client = new ConflictingClient(s3.ClientConfig(), conflicts: int.MaxValue);
        var storage = new S3RawStorage(client, _bucket);

        await Assert.ThrowsAsync<AmazonS3Exception>(() => storage.PutAsync(_content, CancellationToken.None));

        Assert.Equal(3, client.Puts);
        Assert.Empty(await KeysAsync());
    }

    private async Task<IReadOnlyList<string>> KeysAsync()
    {
        var listed = await _client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = _bucket });
        return [.. (listed.S3Objects ?? []).Select(item => item.Key)];
    }

    private async Task<DateTime?> LastModifiedAsync(string key) =>
        (await _client.GetObjectMetadataAsync(_bucket, key)).LastModified;

    /// <summary>O 409 do S3 depende de corrida no servidor, então as primeiras gravações falham aqui.</summary>
    private sealed class ConflictingClient(AmazonS3Config config, int conflicts) : AmazonS3Client(config)
    {
        public int Puts { get; private set; }

        public override Task<PutObjectResponse> PutObjectAsync(
            PutObjectRequest request,
            CancellationToken cancellationToken = default)
        {
            Puts++;
            return Puts <= conflicts
                ? throw new AmazonS3Exception("ConditionalRequestConflict") { StatusCode = HttpStatusCode.Conflict }
                : base.PutObjectAsync(request, cancellationToken);
        }
    }
}
