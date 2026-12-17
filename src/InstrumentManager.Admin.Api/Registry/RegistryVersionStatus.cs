namespace InstrumentManager.Admin.Api.Registry;

/// <summary>
/// Ciclo de vida de uma versão: <c>Draft → PendingApproval → Approved → Active → Superseded</c>,
/// ou <c>Rejected</c> na revisão. Só uma versão por item fica Active.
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
