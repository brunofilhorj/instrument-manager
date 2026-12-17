using System.Globalization;
using System.Reflection;

namespace InstrumentManager.Contracts.Avro;

/// <summary>
/// Os <c>.avsc</c> versionados no repositório e embutidos no assembly. Uma pasta por evento, um arquivo por versão.
/// </summary>
public static class SchemaFiles
{
    private const string Folder = "Schemas";
    private const string Extension = ".avsc";

    private static readonly Lazy<IReadOnlyList<SchemaFile>> All = new(Load);

    /// <summary>Todas as versões de um evento, da mais antiga para a mais nova.</summary>
    public static IReadOnlyList<SchemaFile> VersionsOf(string eventType)
    {
        var versions = All.Value.Where(file => file.EventType == eventType).OrderBy(file => file.Version).ToArray();
        return versions.Length > 0
            ? versions
            : throw new InvalidOperationException($"Evento '{eventType}' não tem schema em {Folder}/.");
    }

    public static SchemaFile LatestOf(string eventType) => VersionsOf(eventType)[^1];

    public static IReadOnlyList<string> EventTypes() =>
        All.Value.Select(file => file.EventType).Distinct().Order(StringComparer.Ordinal).ToArray();

    private static IReadOnlyList<SchemaFile> Load()
    {
        var assembly = typeof(SchemaFiles).Assembly;
        return assembly.GetManifestResourceNames()
            .Select(name => name.Replace('\\', '/'))
            .Where(name => name.StartsWith(Folder + "/", StringComparison.Ordinal) && name.EndsWith(Extension, StringComparison.Ordinal))
            .Select(name => Read(assembly, name))
            .ToArray();
    }

    private static SchemaFile Read(Assembly assembly, string name)
    {
        // Schemas/<evento>/v<n>.avsc
        var parts = name.Split('/');
        var version = int.Parse(Path.GetFileNameWithoutExtension(parts[2]).TrimStart('v'), CultureInfo.InvariantCulture);
        using var stream = assembly.GetManifestResourceStream(name)
            ?? assembly.GetManifestResourceStream(name.Replace('/', '\\'))
            ?? throw new InvalidOperationException($"Recurso {name} não encontrado.");
        using var reader = new StreamReader(stream);
        return new SchemaFile(parts[1], version, reader.ReadToEnd());
    }
}
