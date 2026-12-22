using System.Reflection;
using InstrumentManager.Domain;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Requirement 1.1 of Phase 2.1: a source name only appears in its own mapper folder, in the Registry seed, in
/// configuration and in tests. Comments count too: they are where a rule tied to one source tends to start.
/// </summary>
public sealed class SourceNameArchitectureTests
{
    private static readonly string[] CodeExtensions = [".cs", ".ts", ".tsx", ".json", ".sql"];
    private static readonly string[] IgnoredFolders = ["bin", "obj", "node_modules", "dist"];

    // The seed: the known ids, the default profiles and retention, and the default field policy.
    private static readonly string[] SeedFiles =
    [
        "InstrumentManager.Domain/Survivorship/KnownSources.cs",
        "InstrumentManager.Domain/Registry/RegistryDefaults.cs",
        "InstrumentManager.Contracts/Policy/field-policy.v1.json",
    ];

    [Fact]
    public void Source_names_only_appear_in_the_allowed_places()
    {
        var root = SourceRoot();
        var names = SourceNames(root);

        var violations = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(file => IsCode(file.Relative))
            .SelectMany(file => Violations(file.Relative, File.ReadAllLines(file.Path), names))
            .ToArray();

        Assert.True(violations.Length == 0, "Source name outside its place:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void Every_known_source_and_mapper_folder_is_covered()
    {
        var names = SourceNames(SourceRoot());

        Assert.Contains("inoa", names, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("nelogica", names, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(KnownSources.Curatorship, names, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("InstrumentManager.Normalizer/Pipeline/Some.cs", true)]
    [InlineData("InstrumentManager.Sources/MapperRegistry.cs", true)]
    [InlineData("InstrumentManager.Sources/Nelogica/Other.cs", true)]
    [InlineData("InstrumentManager.Admin.Web/src/registry/view.ts", true)]
    [InlineData("InstrumentManager.Sources/Inoa/InoaMapper.cs", false)]
    [InlineData("InstrumentManager.Domain/Registry/RegistryDefaults.cs", false)]
    [InlineData("InstrumentManager.Landing/appsettings.json", false)]
    [InlineData("InstrumentManager.Admin.Web/src/registry/view.test.ts", false)]
    [InlineData("InstrumentManager.Admin.Web/src/test/registry.ts", false)]
    public void The_scan_tells_allowed_places_apart(string file, bool isViolation) =>
        Assert.Equal(isViolation, Violations(file, ["if (sourceId == \"inoa\")"], ["Inoa", "Nelogica"]).Any());

    private static IEnumerable<string> Violations(string file, string[] lines, IReadOnlyCollection<string> names)
    {
        if (SeedFiles.Contains(file) || IsConfiguration(file) || IsWebTest(file))
            yield break;

        var forbidden = names
            .Where(name => !file.StartsWith($"InstrumentManager.Sources/{name}/", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        for (var index = 0; index < lines.Length; index++)
        {
            foreach (var name in forbidden.Where(name => lines[index].Contains(name, StringComparison.OrdinalIgnoreCase)))
                yield return $"{file}:{index + 1} ({name})";
        }
    }

    /// <summary>The mapper folders and the known ids, so a new source is covered without touching this test.</summary>
    private static IReadOnlyCollection<string> SourceNames(string root) =>
        Directory.EnumerateDirectories(Path.Combine(root, "InstrumentManager.Sources"))
            .Select(path => Path.GetFileName(path))
            .Where(name => !IgnoredFolders.Contains(name))
            .Concat(typeof(KnownSources).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(field => (string)field.GetRawConstantValue()!)
                .Where(id => id != KnownSources.Curatorship))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool IsCode(string file) =>
        CodeExtensions.Contains(Path.GetExtension(file)) && !file.Split('/').Any(IgnoredFolders.Contains);

    private static bool IsConfiguration(string file) =>
        Path.GetFileName(file).StartsWith("appsettings", StringComparison.Ordinal)
        || Path.GetFileName(file) == "launchSettings.json";

    private static bool IsWebTest(string file) =>
        file.StartsWith("InstrumentManager.Admin.Web/src/test/", StringComparison.Ordinal)
        || file.EndsWith(".test.ts", StringComparison.Ordinal)
        || file.EndsWith(".test.tsx", StringComparison.Ordinal);

    private static string SourceRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "InstrumentManager.Sources");
            if (Directory.Exists(candidate))
                return Path.GetDirectoryName(candidate)!;
        }

        throw new DirectoryNotFoundException($"src was not found from {AppContext.BaseDirectory}.");
    }
}
