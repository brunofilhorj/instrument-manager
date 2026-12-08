using System.Text.Json;
using System.Text.Json.Serialization;

namespace InstrumentManager.Domain;

public static class ExtensionJson
{
    public const int SchemaVersion = 1;

    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowOutOfOrderMetadataProperties = true,
    };

    public static string Serialize(InstrumentExtension extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        return JsonSerializer.Serialize(extension, Options);
    }

    public static InstrumentExtension Deserialize(string json)
    {
        var extension = JsonSerializer.Deserialize<InstrumentExtension>(json, Options)
            ?? throw new InvalidOperationException("Extensão vazia.");

        if (extension.SchemaVersion != SchemaVersion)
            throw new InvalidOperationException(
                $"Versão de extensão {extension.SchemaVersion} não é suportada. Esperada: {SchemaVersion}.");

        return extension;
    }
}
