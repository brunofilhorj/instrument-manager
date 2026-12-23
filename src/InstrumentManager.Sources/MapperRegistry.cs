namespace InstrumentManager.Sources;

/// <summary>
/// Mappers by format, shared by the Landing, the Normalizer and <c>reproject</c>. Hosts pick a mapper by the
/// batch format and never name a source.
/// </summary>
public sealed class MapperRegistry
{
    private readonly Dictionary<string, IInstrumentMapper> _mappers = new(StringComparer.Ordinal);

    public MapperRegistry(IEnumerable<IInstrumentMapper> mappers)
    {
        ArgumentNullException.ThrowIfNull(mappers);
        foreach (var mapper in mappers)
        {
            if (!_mappers.TryAdd(mapper.Format, mapper))
            {
                throw new InvalidOperationException(
                    $"Format {mapper.Format} has two mappers: {_mappers[mapper.Format].GetType().Name} and {mapper.GetType().Name}.");
            }
        }
    }

    public IReadOnlyCollection<string> Formats => _mappers.Keys;

    /// <summary>
    /// Finds every mapper of this assembly. Found by type instead of listed, so a new source only touches its own folder.
    /// </summary>
    public static MapperRegistry Discover() => new(
        typeof(MapperRegistry).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(typeof(IInstrumentMapper)))
            .Select(type => (IInstrumentMapper)Activator.CreateInstance(type)!));

    public IInstrumentMapper? Find(string format) => _mappers.GetValueOrDefault(format);

    public IInstrumentMapper Require(string format) =>
        Find(format) ?? throw new InvalidOperationException($"Format {format} has no mapper.");
}
