using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Integration.Tests;

/// <summary>A Registry collection the test changes by hand.</summary>
internal sealed class FixedCollection<T>(Func<T, string> keyOf) : IRegistryCollection<T>
    where T : class
{
    private readonly Dictionary<string, IRegistryConfig<T>> _items = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<IRegistryConfig<T>> All => _items.Values.ToArray();

    public IRegistryConfig<T>? Find(string key) => _items.GetValueOrDefault(key);

    public void Set(T value, int? version = 1) => _items[keyOf(value)] = new Entry(value, version);

    private sealed record Entry(T Current, int? Version) : IRegistryConfig<T>
    {
        public RegistryConfigOrigin Origin => RegistryConfigOrigin.CodeDefault;
    }
}
