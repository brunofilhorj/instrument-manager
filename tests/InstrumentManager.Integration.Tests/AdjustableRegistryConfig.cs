using InstrumentManager.Registry.Client;

namespace InstrumentManager.Integration.Tests;

/// <summary>Item do Registry que o teste troca de versão à mão, como se um evento tivesse chegado.</summary>
internal sealed class AdjustableRegistryConfig<T>(T current, int? version) : IRegistryConfig<T>
    where T : class
{
    public T Current { get; private set; } = current;

    public RegistryConfigOrigin Origin => Version is null ? RegistryConfigOrigin.CodeDefault : RegistryConfigOrigin.Registry;

    public int? Version { get; private set; } = version;

    public void Activate(T value, int version)
    {
        Current = value;
        Version = version;
    }
}
