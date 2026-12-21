namespace InstrumentManager.Landing.Storage;

/// <summary>
/// Grava o payload em disco, com o nome do arquivo igual ao hash SHA-256.
/// O arquivo não é reescrito: o conteúdo é imutável depois da primeira gravação.
/// </summary>
public sealed class LocalDiskRawStorage : IRawStorage
{
    private readonly string _root;

    public LocalDiskRawStorage(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("Diretório raiz vazio.", nameof(root));

        _root = Path.GetFullPath(root);
    }

    public string Root => _root;

    public async Task<RawObject> PutAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var hash = ContentHash.Sha256Hex(content.Span);
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, hash);

        if (!File.Exists(path))
            await WriteOnceAsync(path, content, cancellationToken);

        return await ExistingAsync(path, hash, content, cancellationToken);
    }

    public Task DeleteAsync(string objectUri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = PathInsideRoot(objectUri);
        if (File.Exists(path))
            File.Delete(path);

        return Task.CompletedTask;
    }

    public async Task<ReadOnlyMemory<byte>> GetAsync(string objectUri, CancellationToken cancellationToken)
    {
        var path = PathInsideRoot(objectUri);
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        var hash = ContentHash.Sha256Hex(bytes);
        if (!string.Equals(Path.GetFileName(path), hash, StringComparison.Ordinal))
            throw new InvalidOperationException($"O arquivo {path} não confere com o hash do conteúdo.");

        return bytes;
    }

    private async Task WriteOnceAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var temp = path + "." + Guid.NewGuid().ToString("n") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, content.ToArray(), cancellationToken);
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Outra gravação do mesmo hash chegou primeiro. O conteúdo é o mesmo.
            }
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private async Task<RawObject> ExistingAsync(
        string path,
        string hash,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
    {
        var existing = await File.ReadAllBytesAsync(path, cancellationToken);
        if (!existing.AsSpan().SequenceEqual(content.Span))
            throw new InvalidOperationException($"O objeto {hash} já existe com bytes diferentes.");

        return new RawObject(new Uri(path).AbsoluteUri, hash, existing.LongLength);
    }

    private string PathInsideRoot(string objectUri)
    {
        if (string.IsNullOrWhiteSpace(objectUri))
            throw new ArgumentException("URI vazia.", nameof(objectUri));

        var path = Path.GetFullPath(new Uri(objectUri, UriKind.Absolute).LocalPath);
        var root = _root.EndsWith(Path.DirectorySeparatorChar)
            ? _root
            : _root + Path.DirectorySeparatorChar;
        if (!path.StartsWith(root, StringComparison.Ordinal) || Path.GetDirectoryName(path) != _root)
            throw new ArgumentException("URI fora do armazenamento local.", nameof(objectUri));

        return path;
    }
}
