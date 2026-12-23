using InstrumentManager.Domain;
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
        var raw = new RawEnvelope(
            KnownSources.Inoa,
            "batch",
            InoaFormats.Json,
            File.ReadAllBytes(PathOf(fileName)),
            observedAt,
            fileName,
            new Dictionary<string, string>());
        return Assert.Single(new InoaMapper().Map(raw, DateOnly.FromDateTime(observedAt.UtcDateTime)).ClaimSets());
    }

    public static string PathOf(string fileName) => Find("inoa", fileName);

    /// <summary>Fonte e tipo inventados, de <c>samples/synthetic</c>.</summary>
    public static string SyntheticPathOf(string fileName) => Find("synthetic", fileName);

    private static string Find(string folder, string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "samples", folder, fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"Amostra {fileName} não encontrada a partir de {AppContext.BaseDirectory}.");
    }
}
