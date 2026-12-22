using System.Text.Json;
using System.Text.Json.Serialization;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Leitura do conteúdo de uma versão no tipo do Domain, que valida as próprias invariantes.
/// As opções são as mesmas do Admin.Api (<c>RegistryContentJson</c>): camelCase e enums por nome.
/// </summary>
public static class RegistryContent
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },

        // Sem isto, um campo esquecido viraria o primeiro valor do enum: um modo ausente seria Active.
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>O valor no tipo do Domain. Conteúdo nulo ou inválido sobe como exceção.</summary>
    public static T Parse<T>(JsonElement content)
        where T : class =>
        content.Deserialize<T>(Options)
        ?? throw new JsonException($"Conteúdo nulo para {typeof(T).Name}.");

    /// <summary>Exceções de conteúdo que não desserializa ou que o Domain recusa.</summary>
    public static bool IsInvalidContent(Exception exception) =>
        exception is JsonException or ArgumentException or InvalidOperationException;
}
