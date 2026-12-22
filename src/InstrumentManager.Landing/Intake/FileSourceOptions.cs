using InstrumentManager.Sources;

namespace InstrumentManager.Landing.Intake;

/// <summary>
/// One entry of <c>Landing:Sources:&lt;sourceId&gt;</c>: the directory the source drops files in and their format.
/// A new source that arrives by file only needs an entry here, a mapper for the format and a profile in the Registry.
/// </summary>
public sealed record FileSourceOptions(string SourceId, string Directory, string Format)
{
    public const string SectionName = "Landing:Sources";

    /// <summary>An incomplete entry or a format without a mapper stops the host: its batches would only fail later.</summary>
    public static IReadOnlyList<FileSourceOptions> From(IConfiguration configuration, MapperRegistry mappers)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(mappers);
        return configuration.GetSection(SectionName).GetChildren().Select(entry => Read(entry, mappers)).ToArray();
    }

    private static FileSourceOptions Read(IConfigurationSection entry, MapperRegistry mappers)
    {
        var format = Required(entry, nameof(Format));
        if (mappers.Find(format) is null)
        {
            throw new InvalidOperationException(
                $"{entry.Path}:{nameof(Format)} '{format}' has no mapper. Known formats: {string.Join(", ", mappers.Formats.Order(StringComparer.Ordinal))}.");
        }

        return new FileSourceOptions(entry.Key, Required(entry, nameof(Directory)), format);
    }

    private static string Required(IConfigurationSection entry, string name) =>
        entry[name] is { } value && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : throw new InvalidOperationException($"{entry.Path}:{name} is required.");
}
