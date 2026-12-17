namespace InstrumentManager.Admin.Api.Registry;

/// <summary>Item da carga inicial: vira a versão 1 Active quando o item ainda não existe.</summary>
public sealed record RegistrySeedItem(RegistryItemKind Kind, string Key, string Content);
