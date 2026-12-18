using InstrumentManager.Sources;
using InstrumentManager.Domain;

namespace InstrumentManager.Sources.Nelogica;

public sealed class NelogicaFileSource : IFileInstrumentSource
{
    private readonly string _directory;
    private readonly TimeProvider _time;

    public NelogicaFileSource(string directory, TimeProvider? time = null)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("Directory is required.", nameof(directory));

        _directory = Path.GetFullPath(directory);
        _time = time ?? TimeProvider.System;
    }

    public string SourceId => KnownSources.Nelogica;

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
        return Task.FromResult(Directory.Exists(_directory)
            ? SourceHealth.Healthy()
            : SourceHealth.Unhealthy($"Directory does not exist: {_directory}"));
    }

    private async Task PublishIfChangedAsync(ISourceContext context, string path, CancellationToken cancellationToken)
    {
        var payload = await File.ReadAllBytesAsync(path, cancellationToken);
        var fileName = Path.GetFileName(path);
        var hash = PayloadDigest.Sha256Hex(payload);
        var checkpointKey = $"{SourceId}\n{_directory}\n{fileName}";
        var stored = await context.Checkpoints.ReadAsync(checkpointKey, cancellationToken);
        if (stored == hash)
            return;

        var envelope = new RawEnvelope(
            SourceId,
            PayloadDigest.BatchId(hash, fileName),
            NelogicaFormats.Json,
            payload,
            _time.GetUtcNow(),
            fileName,
            new Dictionary<string, string> { ["fileName"] = fileName });

        await context.PublishAsync(envelope, cancellationToken);
        await context.Checkpoints.WriteAsync(checkpointKey, hash, cancellationToken);
    }

    private static IEnumerable<string> JsonFiles(string directory) =>
        Directory.EnumerateFiles(directory)
            .Where(path => Path.GetFileName(path).EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal);
}
