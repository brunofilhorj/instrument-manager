namespace InstrumentManager.Registry.Client;

/// <summary>
/// Todos os itens de um tipo do Registry, inclusive os criados com o host no ar. Para tipos com um item por
/// chave, como o perfil de fonte. Busque o item a cada uso, sem guardar: a coleção cresce quando um item novo é
/// publicado no <c>im.admin.v1</c>.
/// </summary>
public interface IRegistryCollection<out T>
{
    /// <summary>Os itens com versão em uso, em ordem de chave.</summary>
    IReadOnlyList<IRegistryConfig<T>> All { get; }

    /// <summary>O item da chave, sem diferenciar maiúsculas, ou <c>null</c> se ele não existe.</summary>
    IRegistryConfig<T>? Find(string key);
}
