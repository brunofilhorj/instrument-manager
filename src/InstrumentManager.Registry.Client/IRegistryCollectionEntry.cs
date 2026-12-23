namespace InstrumentManager.Registry.Client;

/// <summary>Visão sem o tipo de uma <see cref="RegistryCollection{T}"/>, para o catálogo cuidar dela com os itens avulsos.</summary>
public interface IRegistryCollectionEntry
{
    string Kind { get; }

    IReadOnlyList<IRegistryConfigEntry> Entries { get; }

    /// <summary>Falso enquanto a lista do Registry não foi lida por inteiro: pode haver item que o host não conhece.</summary>
    bool IsComplete { get; }

    Task LoadAsync(CancellationToken cancellationToken);

    /// <summary>Completa a lista, se preciso, e tenta de novo o Registry para os itens no fallback.</summary>
    Task RetryRegistryAsync(CancellationToken cancellationToken);

    /// <summary>Aplica uma versão publicada; se a chave é nova, o item passa a existir.</summary>
    Task ApplyAsync(RegistryItemKey key, RegistryActiveVersion published, CancellationToken cancellationToken);
}
