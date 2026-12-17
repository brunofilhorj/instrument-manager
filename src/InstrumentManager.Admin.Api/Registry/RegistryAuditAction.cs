namespace InstrumentManager.Admin.Api.Registry;

/// <summary>O que aconteceu com a versão em cada linha da auditoria.</summary>
public enum RegistryAuditAction
{
    Seeded,
    Proposed,
    Submitted,
    Approved,
    Rejected,
    Activated,
    Superseded,
}
