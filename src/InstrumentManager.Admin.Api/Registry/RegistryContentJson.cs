using System.Text.Json;
using System.Text.Json.Serialization;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Admin.Api.Registry;

/// <summary>
/// Forma JSON do conteúdo de cada tipo de configuração. O conteúdo só é aceito se desserializar no tipo
/// do Domain, que valida as próprias invariantes; assim o Registry nunca guarda configuração que os hosts
/// não conseguem carregar.
/// </summary>
public static class RegistryContentJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize<T>(T content) => JsonSerializer.Serialize(content, Options);

    /// <summary>Valida o conteúdo para o tipo e a chave; devolve o erro ou <c>null</c>.</summary>
    public static RegistryError? Validate(RegistryItemKind kind, string key, string content)
    {
        try
        {
            var parsed = Deserialize(kind, content)
                ?? throw new JsonException("conteúdo nulo.");
            return CheckKey(kind, key, parsed);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return RegistryError.InvalidContent(kind, exception.Message);
        }
    }

    private static object? Deserialize(RegistryItemKind kind, string content) => kind switch
    {
        RegistryItemKind.SourceProfile => JsonSerializer.Deserialize<SourceProfile>(content, Options),
        RegistryItemKind.FieldPolicySet => JsonSerializer.Deserialize<FieldPolicySet>(content, Options),
        RegistryItemKind.CurationSla => JsonSerializer.Deserialize<CurationSla>(content, Options),
        RegistryItemKind.RetentionPolicy => JsonSerializer.Deserialize<RetentionPolicy>(content, Options),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tipo de configuração desconhecido."),
    };

    // O perfil é chaveado pela fonte; uma chave diferente do SourceId do conteúdo criaria dois perfis da mesma fonte.
    private static RegistryError? CheckKey(RegistryItemKind kind, string key, object parsed) =>
        parsed is SourceProfile profile && !string.Equals(profile.SourceId, key, StringComparison.Ordinal)
            ? RegistryError.InvalidContent(kind, $"chave '{key}' diferente do sourceId '{profile.SourceId}'.")
            : null;
}
