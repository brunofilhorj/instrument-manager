using System.Text.Json;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Lê os payloads reais de <c>samples/inoa</c> e os passa pelo <see cref="InoaMapper"/>.
/// </summary>
internal static class InoaSamples
{
    public static InstrumentClaimSet Map(string fileName, DateTimeOffset observedAt)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(PathOf(fileName)));
        return Assert.Single(InoaMapper.Map(document.RootElement, observedAt, DateOnly.FromDateTime(observedAt.UtcDateTime)));
    }

    private static string PathOf(string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa", fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"Amostra {fileName} não encontrada a partir de {AppContext.BaseDirectory}.");
    }
}
