using System.Globalization;
using System.Text.Json;

namespace InstrumentManager.Sources.Inoa;

internal sealed class InoaClaimList
{
    private readonly List<Claim> _claims = [];

    public void Text(string path, string? value)
    {
        if (value is null || InoaNormalizer.ContainsEmail(value))
            return;

        Add(path, JsonSerializer.SerializeToElement(value));
    }

    public void Number(string path, int? value) => Number(path, value is null ? null : (decimal)value.Value);

    public void Number(string path, decimal? value)
    {
        if (value is null || value <= 0)
            return;

        Add(path, JsonSerializer.SerializeToElement(value.Value));
    }

    public void Date(string path, DateOnly? value) =>
        Text(path, value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    public void Flag(string path, bool? value)
    {
        if (value is null)
            return;

        Add(path, JsonSerializer.SerializeToElement(value.Value));
    }

    public void Object(string path, JsonElement? value)
    {
        if (value is null || value.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return;

        Add(path, value.Value.Clone());
    }

    public IReadOnlyList<Claim> Build() => _claims;

    private void Add(string path, JsonElement value) =>
        _claims.Add(new Claim(path, value, ValidFrom: null, Confidence: null));
}
