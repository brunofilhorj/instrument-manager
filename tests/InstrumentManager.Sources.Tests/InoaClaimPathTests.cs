using InstrumentManager.Domain;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

/// <summary>
/// Os caminhos canônicos viram JSON aninhado na Query API. Um caminho não pode ser valor e prefixo de outro
/// (<c>a</c> e <c>a.b</c>): o modelo canônico não permite, e este teste segura isso nos mapeadores.
/// </summary>
public sealed class InoaClaimPathTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);

    [Fact]
    public void Map_SamplePaths_NeverPrefixAnotherPath()
    {
        var samples = Directory.GetFiles(SamplesDirectory(), "*.json");
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var sample in samples)
        {
            var raw = new RawEnvelope(
                KnownSources.Inoa,
                "batch",
                InoaFormats.Json,
                File.ReadAllBytes(sample),
                ObservedAt,
                null,
                new Dictionary<string, string>());
            foreach (var set in new InoaMapper().Map(raw, Today).ClaimSets())
                paths.UnionWith(set.Claims.Select(claim => claim.Path));
        }

        var collisions = paths
            .SelectMany(path => paths.Where(other => other.StartsWith(path + ".", StringComparison.Ordinal))
                .Select(other => $"{path} / {other}"))
            .ToList();
        var emptySegments = paths.Where(path => path.Split('.').Any(string.IsNullOrEmpty)).ToList();

        Assert.NotEmpty(paths);
        Assert.Empty(collisions);
        Assert.Empty(emptySegments);
    }

    private static string SamplesDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa");
            if (Directory.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"samples/inoa não encontrado a partir de {AppContext.BaseDirectory}.");
    }
}
