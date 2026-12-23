namespace InstrumentManager.Sources;

/// <summary>
/// Reads the JSON files a source drops in a directory. It serves every source: the id and the format come from
/// configuration. A file is published again only when its content changes.
/// </summary>
public sealed class FileInstrumentSource : IInstrumentSource
{
    private readonly string _directory;
    private readonly TimeProvider _time;

    public FileInstrumentSource(string sourceId, string directory, string format, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(format);

        _directory = Path.GetFullPath(directory);
        _time = time ?? TimeProvider.System;
        SourceId = sourceId.Trim();
        Format = format.Trim();
    }

    public string SourceId { get; }

    public string Format { get; }

    public string DirectoryPath => _directory;

    public SourceCapabilities Capabilities => SourceCapabilities.Pull | SourceCapabilities.Snapshot;

    public async Task StartAsync(ISourceContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!Directory.Exists(_directory))
            throw new DirectoryNotFoundException($"Payload directory not found: {_directory}");

        foreach (var path in JsonFiles(_directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await PublishIfChangedAsync(context, path, cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<SourceHealth> CheckHealthAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(_directory))
            return Task.FromResult(SourceHealth.Unhealthy($"Directory does not exist: {_directory}"));

        return Task.FromResult(SourceHealth.Healthy());
    }

    private async Task PublishIfChangedAsync(ISourceContext context, string path, CancellationToken cancellationToken)
    {
        var payload = await File.ReadAllBytesAsync(path, cancellationToken);
        var fileName = Path.GetFileName(path);
        var hash = PayloadDigest.Sha256Hex(payload);
        var checkpointKey = CheckpointKey(fileName);
        var stored = await context.Checkpoints.ReadAsync(checkpointKey, cancellationToken);
        if (stored == hash)
            return;

        var envelope = new RawEnvelope(
            SourceId,
            PayloadDigest.BatchId(hash, fileName),
            Format,
            payload,
            _time.GetUtcNow(),
            fileName,
            new Dictionary<string, string> { ["fileName"] = fileName });

        await context.PublishAsync(envelope, cancellationToken);
        await context.Checkpoints.WriteAsync(checkpointKey, hash, cancellationToken);
    }

    private string CheckpointKey(string fileName) => $"{SourceId}\n{_directory}\n{fileName}";

    private static IEnumerable<string> JsonFiles(string directory) =>
        Directory.EnumerateFiles(directory)
            .Where(path => Path.GetFileName(path).EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal);
}
