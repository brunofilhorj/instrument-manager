namespace InstrumentManager.Registry.Client;

/// <summary>
/// Visão sem o tipo de um <see cref="RegistryConfig{T}"/>, para o catálogo carregar, recarregar e medir
/// todos os itens do host juntos.
/// </summary>
public interface IRegistryConfigEntry
{
    RegistryItemKey Key { get; }

    RegistryConfigOrigin Origin { get; }

    int? Version { get; }

    /// <summary>Carga da subida, em cascata: Registry → cópia local → padrão do código.</summary>
    Task LoadAsync(CancellationToken cancellationToken);

    /// <summary>Tenta de novo o Registry; sem resposta, mantém o que está em uso.</summary>
    Task RetryRegistryAsync(CancellationToken cancellationToken);

    /// <summary>Aplica uma versão publicada no <c>im.admin.v1</c>, se for mais nova que a em uso.</summary>
    Task ApplyAsync(RegistryActiveVersion published, CancellationToken cancellationToken);
}
