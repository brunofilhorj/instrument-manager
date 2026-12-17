namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>Diretório próprio do teste, apagado no fim.</summary>
internal sealed class TemporaryDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "im-registry-" + Guid.CreateVersion7().ToString("n"));

    public void Dispose()
    {
        if (Directory.Exists(Path))
            Directory.Delete(Path, recursive: true);
    }
}
