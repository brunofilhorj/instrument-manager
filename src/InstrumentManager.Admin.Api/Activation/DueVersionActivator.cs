using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Admin.Api.Registry;

namespace InstrumentManager.Admin.Api.Activation;

/// <summary>
/// Ativa as versões aprovadas cuja vigência futura já chegou (decisão 9 do design da Fase 1). Cada ativação é a
/// do <see cref="RegistryStore.ActivateAsync"/>, que trava a versão: com duas instâncias, a segunda encontra a
/// versão já Active e recebe a falha de transição, sem gravar nada.
/// </summary>
public sealed class DueVersionActivator(RegistryStore registry, ILogger<DueVersionActivator> logger)
{
    /// <summary>Ativa o que venceu e devolve as versões que esta chamada ativou.</summary>
    public async Task<IReadOnlyList<RegistryVersion>> ActivateDueAsync(CancellationToken cancellationToken)
    {
        var activated = new List<RegistryVersion>();
        foreach (var versionId in await registry.ListDueAsync(cancellationToken))
        {
            var result = await registry.ActivateAsync(versionId, cancellationToken);
            if (result.IsSuccess)
                activated.Add(result.Version!);
            else
                logger.LogWarning("Registry version {VersionId} not activated: {Code}.", versionId, result.Error!.Code);
        }

        return activated;
    }
}
