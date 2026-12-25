using System.Globalization;

namespace InstrumentManager.Domain;

/// <summary>
/// Value of the <see cref="IdentifierType.SELIC_CODE"/> alias. The SELIC code names the bond family, and every maturity
/// repeats it, so the alias is the code together with the maturity: <c>760199@20261201</c>.
/// </summary>
public static class SelicCode
{
    /// <summary>Null when either part is missing: the code alone would match another bond.</summary>
    public static string? Compose(string? code, DateOnly? maturityDate) =>
        string.IsNullOrWhiteSpace(code) || maturityDate is null
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{code.Trim()}@{maturityDate.Value:yyyyMMdd}");
}
