namespace InstrumentManager.Admin.Api.Registry;

/// <summary>Um item do Registry e o número da versão Active dele (nulo enquanto nenhuma foi ativada).</summary>
public sealed record RegistryItem(
    Guid ItemId,
    RegistryItemKind Kind,
    string Key,
    int? ActiveVersion,
    DateTimeOffset CreatedAt);
