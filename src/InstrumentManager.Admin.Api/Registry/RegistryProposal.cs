namespace InstrumentManager.Admin.Api.Registry;

/// <summary>
/// Pedido de nova versão de um item. <see cref="Content"/> é o JSON do tipo de configuração;
/// <see cref="EffectiveFrom"/> nulo ativa na aprovação.
/// </summary>
public sealed record RegistryProposal(
    RegistryItemKind Kind,
    string Key,
    string Content,
    string Author,
    string Reason,
    DateTimeOffset? EffectiveFrom = null);
