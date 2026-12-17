namespace InstrumentManager.Registry.Client;

/// <summary>
/// De onde veio a configuração em uso, na ordem do fallback (decisão 11 do design da Fase 1):
/// o Registry, a última versão carregada (cópia local do host) ou o padrão do código.
/// </summary>
public enum RegistryConfigOrigin
{
    Registry,
    LocalCopy,
    CodeDefault,
}
