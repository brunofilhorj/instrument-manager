using System.Text.Json;

namespace InstrumentManager.Domain;

internal static class ClaimValues
{
    public static bool AreEqual(JsonElement left, JsonElement right, decimal? tolerance)
    {
        if (left.ValueKind == JsonValueKind.Number && right.ValueKind == JsonValueKind.Number)
        {
            var delta = left.GetDecimal() - right.GetDecimal();
            if (delta < 0)
                delta = -delta;
            return delta <= (tolerance ?? 0m);
        }

        if (left.ValueKind == JsonValueKind.String && right.ValueKind == JsonValueKind.String)
        {
            return string.Equals(
                left.GetString()?.Trim(),
                right.GetString()?.Trim(),
                StringComparison.Ordinal);
        }

        return JsonElement.DeepEquals(left, right);
    }
}
