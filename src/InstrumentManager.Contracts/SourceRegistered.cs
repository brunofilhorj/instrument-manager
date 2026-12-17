using System.Text.Json;

namespace InstrumentManager.Contracts;

/// <summary>
/// Versão nova do perfil de uma fonte passou a valer no Registry. Sai no tópico compactado <c>im.admin.v1</c>
/// com o <c>SourceId</c> como chave, então quem entra depois lê o perfil vigente de cada fonte.
/// </summary>
/// <param name="SourceId">Fonte do perfil. É também a chave da mensagem.</param>
/// <param name="Version">Número da versão ativada no Registry.</param>
/// <param name="Profile">Perfil completo (alvos, modo, SLA de frescor), no JSON do Registry.</param>
public sealed record SourceRegistered(
    string SourceId,
    int Version,
    JsonElement Profile);
