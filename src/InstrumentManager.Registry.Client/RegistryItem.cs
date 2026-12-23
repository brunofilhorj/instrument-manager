namespace InstrumentManager.Registry.Client;

/// <summary>
/// Um item que o host lê do Registry, com o padrão do código: o último degrau do fallback. Sem padrão, o item só
/// tem valor depois de uma versão carregada; é o caso dos que a <see cref="RegistryCollection{T}"/> descobre.
/// </summary>
public sealed record RegistryItem<T>(RegistryItemKey Key, T? CodeDefault = null)
    where T : class;
