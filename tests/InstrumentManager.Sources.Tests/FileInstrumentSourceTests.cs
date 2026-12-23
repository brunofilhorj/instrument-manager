using InstrumentManager.Sources;

namespace InstrumentManager.Sources.Tests;

public sealed class FileInstrumentSourceTests : IDisposable
{
    private static readonly DateTimeOffset ReceivedAt = new(2026, 12, 8, 15, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "im-file-source-" + Guid.NewGuid().ToString("N"));

    public FileInstrumentSourceTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public async Task Publishes_each_json_file_as_a_raw_envelope()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "b.json"), """{"symbol":"BBB"}""");
        await File.WriteAllTextAsync(Path.Combine(_directory, "a.json"), """{"symbol":"AAA"}""");
        await File.WriteAllTextAsync(Path.Combine(_directory, "note.txt"), "fora do formato");

        var context = new CollectingSourceContext();
        var source = new FileInstrumentSource("parceiro", _directory, "parceiro.v1", new FixedTime(ReceivedAt));

        await source.StartAsync(context, CancellationToken.None);

        Assert.Collection(
            context.Published,
            envelope => Assert.Equal("a.json", envelope.ExternalOffset),
            envelope => Assert.Equal("b.json", envelope.ExternalOffset));
        var first = context.Published[0];
        var payload = File.ReadAllBytes(Path.Combine(_directory, "a.json"));
        Assert.Equal("parceiro", first.SourceId);
        Assert.Equal("parceiro.v1", first.Format);
        Assert.Equal(PayloadDigest.BatchId(PayloadDigest.Sha256Hex(payload), "a.json"), first.BatchId);
        Assert.Equal(ReceivedAt, first.ReceivedAt);
        Assert.Equal("a.json", first.Headers["fileName"]);
        Assert.Equal(SourceCapabilities.Pull | SourceCapabilities.Snapshot, source.Capabilities);
        Assert.Equal(SourceHealthStatus.Healthy, (await source.CheckHealthAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Second_start_skips_a_file_whose_hash_is_already_checkpointed()
    {
        var path = Path.Combine(_directory, "equities.json");
        await File.WriteAllTextAsync(path, """{"symbol":"ENBR3F"}""");
        var context = new CollectingSourceContext();
        var source = new FileInstrumentSource("parceiro", _directory, "parceiro.v1");

        await source.StartAsync(context, CancellationToken.None);
        await source.StartAsync(context, CancellationToken.None);

        Assert.Single(context.Published);

        await File.WriteAllTextAsync(path, """{"symbol":"ENBR3F","isin":"BRENBRACNOR2"}""");
        await source.StartAsync(context, CancellationToken.None);

        Assert.Equal(2, context.Published.Count);
        Assert.NotEqual(context.Published[0].BatchId, context.Published[1].BatchId);
    }

    [Fact]
    public async Task Failed_publish_does_not_advance_the_checkpoint()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "cdb.json"), """{"symbol":"CDBR260086U"}""");
        var context = new CollectingSourceContext { FailPublish = true };
        var source = new FileInstrumentSource("parceiro", _directory, "parceiro.v1");

        await Assert.ThrowsAsync<IOException>(() => source.StartAsync(context, CancellationToken.None));

        context.FailPublish = false;
        await source.StartAsync(context, CancellationToken.None);

        var envelope = Assert.Single(context.Published);
        Assert.Equal("cdb.json", envelope.ExternalOffset);
    }

    [Fact]
    public async Task Missing_directory_is_unhealthy_and_start_fails()
    {
        var missing = Path.Combine(_directory, "ausente");
        var source = new FileInstrumentSource("parceiro", missing, "parceiro.v1");

        var health = await source.CheckHealthAsync(CancellationToken.None);

        Assert.Equal(SourceHealthStatus.Unhealthy, health.Status);
        Assert.Contains(missing, health.Detail, StringComparison.Ordinal);
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            source.StartAsync(new CollectingSourceContext(), CancellationToken.None));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class CollectingSourceContext : ISourceContext
    {
        public List<RawEnvelope> Published { get; } = [];

        public bool FailPublish { get; set; }

        public ICheckpointStore Checkpoints { get; } = new InMemoryCheckpointStore();

        public ValueTask PublishAsync(RawEnvelope envelope, CancellationToken cancellationToken)
        {
            if (FailPublish)
                throw new IOException("landing indisponível");

            Published.Add(envelope);
            return ValueTask.CompletedTask;
        }
    }
}
