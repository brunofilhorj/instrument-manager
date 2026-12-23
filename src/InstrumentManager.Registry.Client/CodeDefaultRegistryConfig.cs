namespace InstrumentManager.Registry.Client;

/// <summary>
/// Item fixo no padrão do código, para host que roda sem o Registry (como na Fase 0) e para testes.
/// Não consulta o Admin.Api nem a cópia local e não muda.
/// </summary>
public sealed class CodeDefaultRegistryConfig<T>(RegistryItem<T> item) : IRegistryConfig<T>
    where T : class
{
    public T Current { get; } = (item ?? throw new ArgumentNullException(nameof(item))).CodeDefault
        ?? throw new ArgumentException($"Item {item.Key} sem padrão do código.", nameof(item));

    public RegistryConfigOrigin Origin => RegistryConfigOrigin.CodeDefault;

    public int? Version => null;
}
