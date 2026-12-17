namespace InstrumentManager.Registry.Client;

/// <summary>
/// Um item que o host lê do Registry, com o padrão do código: o último degrau do fallback.
/// </summary>
public sealed record RegistryItem<T>(RegistryItemKey Key, T CodeDefault)
    where T : class;
