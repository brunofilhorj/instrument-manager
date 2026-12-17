namespace InstrumentManager.Admin.Api.Registry;

/// <summary>Resultado de uma operação do Registry: a versão como ficou, ou o erro esperado.</summary>
public sealed record RegistryResult
{
    private RegistryResult(RegistryVersion? version, RegistryError? error)
    {
        Version = version;
        Error = error;
    }

    public RegistryVersion? Version { get; }

    public RegistryError? Error { get; }

    public bool IsSuccess => Error is null;

    public static RegistryResult Success(RegistryVersion version) => new(version, null);

    public static RegistryResult Failure(RegistryError error) => new(null, error);
}
