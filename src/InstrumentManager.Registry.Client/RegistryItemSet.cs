namespace InstrumentManager.Registry.Client;

/// <summary>
/// Um tipo do Registry lido por inteiro, com os itens que têm padrão no código. Os demais só existem no Registry.
/// </summary>
public sealed record RegistryItemSet<T>(string Kind, IReadOnlyList<RegistryItem<T>> CodeDefaults)
    where T : class;
