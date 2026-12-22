using System.Globalization;
using System.Text;
using System.Text.Json;

namespace InstrumentManager.Sources;

/// <summary>
/// Normalization every mapper shares: text without the "unknown" sentinels, and ISIN and CNPJ with a valid check
/// digit. What depends on one vendor stays in the folder of that source.
/// </summary>
public static class PayloadValues
{
    private static readonly int[] FirstCheckWeights = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
    private static readonly int[] SecondCheckWeights = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

    public static string? Isin(string? raw)
    {
        var text = Text(raw)?.ToUpperInvariant();
        if (text is null || text.Length != 12 || !text.All(char.IsAsciiLetterOrDigit))
            return null;
        if (!char.IsAsciiLetter(text[0]) || !char.IsAsciiLetter(text[1]))
            return null;

        return HasIsinCheckDigit(text) ? text : null;
    }

    public static string? Cnpj(JsonElement value)
    {
        var digits = value.ValueKind switch
        {
            JsonValueKind.String => Digits(value.GetString()),
            JsonValueKind.Number when value.TryGetInt64(out var number) && number > 0 => number.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };

        return Cnpj(digits);
    }

    public static string? Cnpj(string? raw)
    {
        var digits = Digits(raw);
        if (digits is null || digits.Length == 0 || digits.Length > 14 || digits.All(digit => digit == '0'))
            return null;

        // O CDB chega com 13 dígitos: o zero à esquerda volta antes do DV.
        digits = digits.PadLeft(14, '0');
        return HasValidCheckDigits(digits) ? digits : null;
    }

    public static string? Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? Text(value.GetString()) : null;

    public static string? Text(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var collapsed = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (collapsed.Equals("Unset", StringComparison.OrdinalIgnoreCase) || collapsed == "0")
            return null;

        return collapsed;
    }

    private static string? Digits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Trim().Equals("Unset", StringComparison.OrdinalIgnoreCase))
            return null;

        var digits = new string(raw.Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    private static bool HasValidCheckDigits(string cnpj)
    {
        if (cnpj.Distinct().Count() == 1)
            return false;

        return CheckDigit(cnpj, FirstCheckWeights) == cnpj[12]
            && CheckDigit(cnpj, SecondCheckWeights) == cnpj[13];
    }

    private static char CheckDigit(string cnpj, int[] weights)
    {
        var sum = 0;
        for (var index = 0; index < weights.Length; index++)
            sum += (cnpj[index] - '0') * weights[index];

        var remainder = sum % 11;
        var digit = remainder < 2 ? 0 : 11 - remainder;
        return (char)('0' + digit);
    }

    private static bool HasIsinCheckDigit(string isin)
    {
        var digits = new StringBuilder(22);
        foreach (var character in isin)
        {
            if (char.IsAsciiDigit(character))
                digits.Append(character);
            else
                digits.Append(character - 'A' + 10);
        }

        var sum = 0;
        var doubled = false;
        for (var index = digits.Length - 1; index >= 0; index--)
        {
            var number = digits[index] - '0';
            if (doubled)
            {
                number *= 2;
                if (number > 9)
                    number -= 9;
            }

            sum += number;
            doubled = !doubled;
        }

        return sum % 10 == 0;
    }
}
