namespace InstrumentManager.Registry.Client;

/// <summary>Versão do item que passou a valer no host, com a origem de onde veio.</summary>
public sealed record RegistryConfigChange<T>(RegistryItemKey Key, T Value, RegistryConfigOrigin Origin, int? Version)
    where T : class;
