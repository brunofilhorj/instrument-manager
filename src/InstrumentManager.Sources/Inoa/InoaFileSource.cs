using InstrumentManager.Sources;

namespace InstrumentManager.Sources.Inoa;

public sealed class InoaFileSource : IFileInstrumentSource
{
    public const string DefaultSourceId = "inoa";

    private readonly string _directory;
    private readonly TimeProvider _time;

    public InoaFileSource(string directory, TimeProvider? time = null, string sourceId = DefaultSourceId)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("Diretório vazio.", nameof(directory));

        _directory = Path.GetFullPath(directory);
        _time = time ?? TimeProvider.System;
        SourceId = string.IsNullOrWhiteSpace(sourceId)
            ? throw new ArgumentException("SourceId vazio.", nameof(sourceId))
            : sourceId.Trim();
    }

    public string SourceId { get; }

    public string DirectoryPath => _directory;

    public SourceCapabilities Capabilities => SourceCapabilities.Pull | SourceCapabilities.Snapshot;

    public async Task StartAsync(ISourceContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!Directory.Exists(_directory))
            throw new DirectoryNotFoundException($"Diretório de payloads não encontrado: {_directory}");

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
            return Task.FromResult(SourceHealth.Unhealthy($"Diretório inexistente: {_directory}"));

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
            InoaFormats.Json,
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
