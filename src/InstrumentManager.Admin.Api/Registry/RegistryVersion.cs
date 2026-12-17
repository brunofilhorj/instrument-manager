namespace InstrumentManager.Admin.Api.Registry;

/// <summary>
/// Uma versão de um item do Registry como está gravada. <see cref="Approver"/> é quem revisou
/// (aprovou ou rejeitou) e <see cref="ReviewReason"/>, o motivo da revisão.
/// </summary>
public sealed record RegistryVersion(
    Guid VersionId,
    Guid ItemId,
    RegistryItemKind Kind,
    string Key,
    int Number,
    RegistryVersionStatus Status,
    string Content,
    string Author,
    string Reason,
    string? Approver,
    string? ReviewReason,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset CreatedAt);
