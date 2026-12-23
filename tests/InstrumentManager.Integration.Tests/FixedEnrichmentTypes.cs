using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Integration.Tests;

/// <summary>The type of the seed and those registered by the test, with a schema that accepts any object.</summary>
internal sealed class FixedEnrichmentTypes(params string[] names) : IRegistryCollection<EnrichmentType>
{
    private readonly Dictionary<string, IRegistryConfig<EnrichmentType>> _types = names.Select(Create).Append(RegistryDefaults.InstrumentAttributes).ToDictionary(
        type => type.Name,
        type => (IRegistryConfig<EnrichmentType>)new CodeDefaultRegistryConfig<EnrichmentType>(new RegistryItem<EnrichmentType>(
            new RegistryItemKey(nameof(EnrichmentType), type.Name),
            type)),
        StringComparer.OrdinalIgnoreCase);

    private static EnrichmentType Create(string name) => new(
                name,
                1,
                JsonSerializer.SerializeToElement(new { type = "object" }),
                EnrichmentShape.State,
                EnrichmentDestination.Facet,
                Criticality.Normal,
                ["internal"]);

    public IReadOnlyList<IRegistryConfig<EnrichmentType>> All => _types.Values.ToArray();

    public IRegistryConfig<EnrichmentType>? Find(string key) => _types.GetValueOrDefault(key);
}
