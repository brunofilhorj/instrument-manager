namespace InstrumentManager.Registry.Client;

/// <summary>
/// Configuração ativa de um item do Registry, como o host deve usá-la: sempre há um valor, mesmo com o
/// Admin.Api fora do ar. Leia <see cref="Current"/> a cada uso, sem guardar: o valor muda quando uma versão
/// nova é publicada no <c>im.admin.v1</c>.
/// </summary>
public interface IRegistryConfig<out T>
{
    /// <summary>Valor em uso agora.</summary>
    T Current { get; }

    /// <summary>De onde veio <see cref="Current"/>.</summary>
    RegistryConfigOrigin Origin { get; }

    /// <summary>Número da versão no Registry; <c>null</c> com o padrão do código.</summary>
    int? Version { get; }
}
