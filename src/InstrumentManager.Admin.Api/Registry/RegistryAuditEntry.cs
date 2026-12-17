namespace InstrumentManager.Admin.Api.Registry;

/// <summary>Linha da trilha de auditoria: quem fez o quê com qual versão, quando e por quê.</summary>
public sealed record RegistryAuditEntry(
    Guid VersionId,
    RegistryAuditAction Action,
    string Actor,
    RegistryVersionStatus? FromStatus,
    RegistryVersionStatus ToStatus,
    string? Reason,
    DateTimeOffset RecordedAt);
