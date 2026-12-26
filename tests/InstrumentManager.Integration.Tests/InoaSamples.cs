using System.Text;
using System.Text.Json.Nodes;
using InstrumentManager.Domain;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Lê os payloads reais de <c>samples/inoa</c> e os passa pelo <see cref="InoaMapper"/>.
/// </summary>
internal static class InoaSamples
{
    public static InstrumentClaimSet Map(string fileName, DateTimeOffset observedAt) =>
        Map(File.ReadAllBytes(PathOf(fileName)), fileName, observedAt);

    private static InstrumentClaimSet Map(byte[] payload, string fileName, DateTimeOffset observedAt)
    {
        var raw = new RawEnvelope(
            KnownSources.Inoa,
            "batch",
            InoaFormats.Json,
            payload,
            observedAt,
            fileName,
            new Dictionary<string, string>());
        return Assert.Single(new InoaMapper().Map(raw, DateOnly.FromDateTime(observedAt.UtcDateTime)).ClaimSets());
    }

    /// <summary>One item of a sample that is a list, chosen by its symbol.</summary>
    public static InstrumentClaimSet Map(string fileName, string symbol, DateTimeOffset observedAt)
    {
        var item = JsonNode.Parse(File.ReadAllBytes(PathOf(fileName)))!.AsArray()
            .Single(node => node!["symbol"]!.GetValue<string>() == symbol)!;
        return Map(Encoding.UTF8.GetBytes(item.ToJsonString()), fileName, observedAt);
    }

    public static string PathOf(string fileName) => Find("inoa", fileName);

    /// <summary>Dados inventados ou simulados, de <c>samples/synthetic</c>.</summary>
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
