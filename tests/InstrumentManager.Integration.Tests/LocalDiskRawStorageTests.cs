using InstrumentManager.Landing.Storage;

namespace InstrumentManager.Integration.Tests;

public sealed class LocalDiskRawStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "im-raw-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public async Task Put_names_the_file_by_hash_and_keeps_a_single_copy()
    {
        var storage = new LocalDiskRawStorage(_root);
        var content = "equities"u8.ToArray();

        var first = await storage.PutAsync(content, CancellationToken.None);
        var second = await storage.PutAsync(content, CancellationToken.None);

        Assert.Equal(first, second);
        Assert.Equal(ContentHash.Sha256Hex(content), first.Hash);
        Assert.Equal(content.Length, first.Size);
        Assert.EndsWith("/" + first.Hash, new Uri(first.ObjectUri).AbsolutePath, StringComparison.Ordinal);
        Assert.Equal([Path.Combine(_root, first.Hash)], Directory.EnumerateFiles(_root));

        var read = await storage.GetAsync(first.ObjectUri, CancellationToken.None);
        Assert.Equal(content, read.ToArray());
    }

    [Fact]
    public async Task Different_payloads_land_in_different_objects()
    {
        var storage = new LocalDiskRawStorage(_root);

        var equities = await storage.PutAsync("equities"u8.ToArray(), CancellationToken.None);
        var cdb = await storage.PutAsync("cdb"u8.ToArray(), CancellationToken.None);

        Assert.NotEqual(equities.Hash, cdb.Hash);
        Assert.Equal(2, Directory.EnumerateFiles(_root).Count());
    }

    [Fact]
    public async Task S3_addresses_the_object_by_hash_without_uploading()
    {
        var storage = new S3RawStorage("im-raw-dev");
        var hash = ContentHash.Sha256Hex("equities"u8);

        Assert.Equal($"s3://im-raw-dev/{hash}", storage.ObjectUri(hash));
        await Assert.ThrowsAsync<NotSupportedException>(() => storage.PutAsync("equities"u8.ToArray(), CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => storage.GetAsync(storage.ObjectUri(hash), CancellationToken.None));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
