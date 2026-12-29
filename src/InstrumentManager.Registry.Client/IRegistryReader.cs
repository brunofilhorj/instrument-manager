namespace InstrumentManager.Registry.Client;

/// <summary>
/// De onde o host lê o Registry: a Admin.Api por HTTP (<see cref="RegistryApiClient"/>) ou, no mesmo processo, direto.
/// Indisponibilidade sobe como exceção (<see cref="RegistryUnavailableException"/> ou falha de rede); quem chama decide o fallback.
/// </summary>
public interface IRegistryReader
{
    /// <summary>A versão Active, ou <c>null</c> se o item não existe no Registry.</summary>
    Task<RegistryActiveVersion?> GetActiveAsync(RegistryItemKey key, CancellationToken cancellationToken);

    /// <summary>As chaves dos itens do tipo que têm versão Active.</summary>
    Task<IReadOnlyList<string>> ListActiveKeysAsync(string kind, CancellationToken cancellationToken);
}
