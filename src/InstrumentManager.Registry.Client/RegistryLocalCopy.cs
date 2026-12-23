using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Última versão carregada de cada item, num arquivo JSON por item no disco local do host. É o segundo degrau
/// do fallback: o host que já falou com o Registry sobe com o que viu por último, não com o padrão do código.
/// Falha de disco não derruba o host: vira aviso no log e o degrau seguinte.
/// </summary>
public sealed class RegistryLocalCopy(string directory, ILogger<RegistryLocalCopy> logger)
{
    private const string Extension = ".json";

    /// <summary>A cópia gravada, ou <c>null</c> se não há cópia legível.</summary>
    public async Task<RegistryActiveVersion?> ReadAsync(RegistryItemKey key, CancellationToken cancellationToken)
    {
        var path = PathOf(key);
        if (!File.Exists(path))
            return null;

        try
        {
            await using var stream = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<RegistryActiveVersion>(stream, RegistryContent.Options, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Local copy of registry item {Item} at {Path} is unreadable.", key, path);
            return null;
        }
    }

    /// <summary>Chaves do tipo que têm cópia gravada.</summary>
    public IReadOnlyList<string> KeysOf(string kind)
    {
        var prefix = $"{Uri.EscapeDataString(kind)}.";
        try
        {
            return Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory, $"{prefix}*{Extension}")
                    .Select(path => Uri.UnescapeDataString(Path.GetFileName(path)[prefix.Length..^Extension.Length]))
                    .ToArray()
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not list the local copies of {Kind} at {Path}.", kind, directory);
            return [];
        }
    }

    /// <summary>
    /// Grava num arquivo temporário e troca pelo definitivo: uma queda no meio da escrita não deixa cópia truncada.
    /// </summary>
    public async Task SaveAsync(RegistryItemKey key, RegistryActiveVersion version, CancellationToken cancellationToken)
    {
        var path = PathOf(key);
        var temporary = $"{path}.{Guid.CreateVersion7():n}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            await using (var stream = File.Create(temporary))
                await JsonSerializer.SerializeAsync(stream, version, RegistryContent.Options, cancellationToken);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            DiscardTemporary(temporary);
            if (exception is OperationCanceledException)
                throw;

            logger.LogWarning(exception, "Could not save the local copy of registry item {Item} at {Path}.", key, path);
        }
    }

    private void DiscardTemporary(string temporary)
    {
        try
        {
            File.Delete(temporary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not delete the temporary file {Path}.", temporary);
        }
    }

    private string PathOf(RegistryItemKey key) =>
        Path.Combine(directory, $"{Uri.EscapeDataString(key.Kind)}.{Uri.EscapeDataString(key.Key)}{Extension}");
}
