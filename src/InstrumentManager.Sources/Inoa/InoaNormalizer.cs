using System.Buffers;
using System.Globalization;
using System.Text.Json;

namespace InstrumentManager.Sources.Inoa;

public static class InoaNormalizer
{
    private static readonly DateOnly SqlMin = new(1753, 1, 1);
    private static readonly DateOnly FarFuture = new(2999, 12, 31);
    private static readonly DateOnly SentinelFuture = new(9999, 12, 31);
    private static readonly HashSet<string> DailyFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "lastPrice",
        "lastAvgPrice",
        "lastPriceDateTime",
        "lastClosingPrice",
        "lastClosingPriceDateTime",
        "lastAdjustedPrice",
        "previousAdjustedPrice",
        "daysToSettlement",
        "reportDate",
        "origin",
        "lastUpdateTime",
    };

    public static DateOnly? CalendarDate(JsonElement value, bool hasDate)
    {
        if (!hasDate)
            return null;

        return value.ValueKind switch
        {
            JsonValueKind.String => CalendarDate(value.GetString(), hasDate: true),
            JsonValueKind.Number when IsZero(value) => null,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => null,
        };
    }

    public static DateOnly? CalendarDate(string? raw, bool hasDate)
    {
        if (!hasDate || string.IsNullOrWhiteSpace(raw))
            return null;

        var text = raw.Trim();
        if (text.Equals("Unset", StringComparison.OrdinalIgnoreCase) || text == "0")
            return null;

        if (!TryLiteralDate(text, out var date) || IsSentinelDate(date))
            return null;

        return date;
    }

    public static bool IsFutureIssue(DateOnly issueDate, DateOnly today) => issueDate > today;

    public static string? Country(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? Country(value.GetString()) : null;

    public static string? Country(string? raw)
    {
        var text = PayloadValues.Text(raw);
        if (text is null)
            return null;

        var code = text.ToUpperInvariant();
        if (code is "BR" or "BRA")
            return "BR";

        return code.Length == 2 && code.All(char.IsAsciiLetter) ? code : null;
    }

    public static bool IsPersonal(string fieldName) =>
        fieldName.Equals("author", StringComparison.OrdinalIgnoreCase)
        || fieldName.Equals("lastEditor", StringComparison.OrdinalIgnoreCase);

    public static bool IsDaily(string fieldName) =>
        DailyFields.Contains(fieldName)
        || fieldName.EndsWith("DaysUntilMaturity", StringComparison.OrdinalIgnoreCase);

    public static bool ExcludedFromCadastralHash(string fieldName) =>
        IsPersonal(fieldName) || IsDaily(fieldName);

    public static bool ContainsEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        foreach (var token in value.Split([' ', '\t', '\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (IsEmail(token.Trim('<', '>', '"', '\'')))
                return true;
        }

        return false;
    }

    public static string CadastralHash(JsonElement payload)
    {
        if (payload.ValueKind == JsonValueKind.Undefined)
            throw new ArgumentException("Payload indefinido.", nameof(payload));

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonical(writer, payload);
            writer.Flush();
        }

        return PayloadDigest.Sha256Hex(buffer.WrittenSpan);
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    if (ExcludedFromCadastralHash(property.Name))
                        continue;
                    if (property.Value.ValueKind == JsonValueKind.String && ContainsEmail(property.Value.GetString()))
                        continue;

                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && ContainsEmail(item.GetString()))
                        continue;
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;

            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetRawText());
                break;

            case JsonValueKind.True:
            case JsonValueKind.False:
                writer.WriteBooleanValue(element.GetBoolean());
                break;

            default:
                writer.WriteNullValue();
                break;
        }
    }

    private static bool TryLiteralDate(string text, out DateOnly date)
    {
        // O dia civil é o prefixo yyyy-MM-dd. Converter o fuso recuaria o vencimento em Brasília.
        date = default;
        if (text.Length < 10)
            return false;
        if (text.Length > 10 && text[10] is not ('T' or ' '))
            return false;

        return DateOnly.TryParseExact(
            text.AsSpan(0, 10),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private static bool IsSentinelDate(DateOnly date) =>
        date == SqlMin || date == FarFuture || date == SentinelFuture;

    private static bool IsZero(JsonElement value) =>
        value.TryGetDecimal(out var number) && number == 0;

    private static bool IsEmail(string token)
    {
        var at = token.IndexOf('@');
        if (at <= 0 || at != token.LastIndexOf('@'))
            return false;

        var domain = token.AsSpan(at + 1);
        var dot = domain.LastIndexOf('.');
        return dot > 0 && dot < domain.Length - 1;
    }
}
