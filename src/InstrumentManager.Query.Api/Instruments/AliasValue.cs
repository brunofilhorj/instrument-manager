namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Põe o valor pedido na forma em que os aliases são gravados: sem espaços e em caixa alta.
/// </summary>
public static class AliasValue
{
    public static string Normalize(string value) =>
        string.Concat(value.Where(character => !char.IsWhiteSpace(character))).ToUpperInvariant();
}
