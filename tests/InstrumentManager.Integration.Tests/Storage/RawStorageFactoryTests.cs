using InstrumentManager.Landing.Storage;
using Microsoft.Extensions.Configuration;

namespace InstrumentManager.Integration.Tests.Storage;

public sealed class RawStorageFactoryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("Disk")]
    [InlineData("disk")]
    public void Disk_is_the_default(string? kind)
    {
        var storage = Create(("RawStorage", kind), ("StoragePath", "data/raw"), ("S3:Bucket", "im-raw-dev"));

        Assert.Equal(Path.GetFullPath("data/raw"), Assert.IsType<LocalDiskRawStorage>(storage).Root);
    }

    [Fact]
    public void S3_is_chosen_only_by_configuration()
    {
        var storage = Create(
            ("RawStorage", "S3"), ("StoragePath", "data/raw"), ("S3:Bucket", "im-raw-dev"), ("S3:Region", "sa-east-1"));

        Assert.Equal("im-raw-dev", Assert.IsType<S3RawStorage>(storage).Bucket);
    }

    [Fact]
    public void Incomplete_or_unknown_configuration_stops_the_host()
    {
        Assert.Contains("Master:StoragePath", Fails().Message, StringComparison.Ordinal);
        Assert.Contains("Master:S3:Bucket", Fails(("RawStorage", "S3"), ("StoragePath", "x")).Message, StringComparison.Ordinal);
        Assert.Contains("Master:RawStorage", Fails(("RawStorage", "Efs"), ("StoragePath", "x")).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("s3://im-raw-dev")]
    [InlineData("im-raw-dev/landing")]
    public void Bucket_must_be_a_plain_name(string bucket) =>
        Assert.Throws<ArgumentException>(
            () => Create(("RawStorage", "S3"), ("S3:Bucket", bucket), ("S3:Region", "sa-east-1")));

    private static InvalidOperationException Fails(params (string Key, string? Value)[] settings) =>
        Assert.Throws<InvalidOperationException>(() => Create(settings));

    private static IRawStorage Create(params (string Key, string? Value)[] settings) =>
        RawStorageFactory.Create(
            new ConfigurationBuilder()
                .AddInMemoryCollection(settings.ToDictionary(item => $"Master:{item.Key}", item => item.Value))
                .Build(),
            "Master");
}
