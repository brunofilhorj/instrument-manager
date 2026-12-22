namespace InstrumentManager.Registry.Client;

/// <summary>Coleção fixa nos padrões do código, para host sem o Registry, como o <see cref="CodeDefaultRegistryConfig{T}"/>.</summary>
public sealed class CodeDefaultRegistryCollection<T> : IRegistryCollection<T>
    where T : class
{
    private readonly SortedDictionary<string, IRegistryConfig<T>> _items = new(StringComparer.OrdinalIgnoreCase);

    public CodeDefaultRegistryCollection(RegistryItemSet<T> set)
    {
        ArgumentNullException.ThrowIfNull(set);
        foreach (var item in set.CodeDefaults)
            _items.Add(item.Key.Key, new CodeDefaultRegistryConfig<T>(item));
    }

    public IReadOnlyList<IRegistryConfig<T>> All => _items.Values.ToArray();

    public IRegistryConfig<T>? Find(string key) => _items.GetValueOrDefault(key);
}
