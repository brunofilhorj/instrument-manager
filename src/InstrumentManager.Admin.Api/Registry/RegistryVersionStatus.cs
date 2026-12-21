namespace InstrumentManager.Admin.Api.Registry;

/// <summary>
/// Ciclo de vida de uma versão: <c>Draft → PendingApproval → Approved → Active → Superseded</c>,
/// ou <c>Rejected</c> na revisão. Só uma versão por item fica Active. Uma Approved à espera da vigência vai direto
/// a Superseded quando uma versão de número maior entra em vigor antes.
/// </summary>
public enum RegistryVersionStatus
{
    Draft,
    PendingApproval,
    Approved,
    Active,
    Superseded,
    Rejected,
}
