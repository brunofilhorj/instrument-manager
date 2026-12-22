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

        // Sem isto, um campo esquecido viraria o primeiro valor do enum: um modo ausente seria Active.
        RespectRequiredConstructorParameters = true,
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
        RegistryItemKind.EnrichmentType => JsonSerializer.Deserialize<EnrichmentType>(content, Options),
        RegistryItemKind.EnrichmentPolicy => JsonSerializer.Deserialize<EnrichmentPolicy>(content, Options),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tipo de configuração desconhecido."),
    };

    // Uma chave diferente da identidade do conteúdo criaria dois itens da mesma fonte ou do mesmo tipo.
    private static RegistryError? CheckKey(RegistryItemKind kind, string key, object parsed)
    {
        var (field, identity) = parsed switch
        {
            SourceProfile profile => ("sourceId", profile.SourceId),
            EnrichmentType type => ("name", type.Name),
            EnrichmentPolicy policy => ("type", policy.Type),
            _ => (null, null),
        };
        return field is not null && !string.Equals(identity, key, StringComparison.Ordinal)
            ? RegistryError.InvalidContent(kind, $"chave '{key}' diferente do {field} '{identity}'.")
            : null;
    }
}
