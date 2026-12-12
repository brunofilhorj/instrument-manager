using System.Text.Json;

namespace InstrumentManager.Sources;

public sealed record Claim(string Path, JsonElement Value, DateTimeOffset? ValidFrom, double? Confidence)
{
    public string Path { get; } = string.IsNullOrWhiteSpace(Path)
        ? throw new ArgumentException("Caminho do claim vazio.", nameof(Path))
        : Path.Trim();

    public JsonElement Value { get; } = Value.ValueKind == JsonValueKind.Undefined
        ? throw new ArgumentException("Valor do claim indefinido.", nameof(Value))
        : Value;
}
