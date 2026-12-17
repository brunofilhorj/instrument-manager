using System.Text.Json;

namespace InstrumentManager.Contracts;

/// <summary>
/// Versão nova de uma política (de campo, SLA de curadoria ou retenção) passou a valer no Registry.
/// Sai no tópico compactado <c>im.admin.v1</c> com o caminho <c>&lt;Kind&gt;/&lt;Key&gt;</c> como chave.
/// </summary>
/// <param name="Kind">Tipo de configuração: <c>FieldPolicySet</c>, <c>CurationSla</c> ou <c>RetentionPolicy</c>.</param>
/// <param name="Key">Chave do item no Registry (<c>default</c> nos tipos de item único).</param>
/// <param name="Version">Número da versão ativada no Registry.</param>
/// <param name="Content">Configuração completa, no JSON do Registry.</param>
public sealed record PolicyChanged(
    string Kind,
    string Key,
    int Version,
    JsonElement Content);
