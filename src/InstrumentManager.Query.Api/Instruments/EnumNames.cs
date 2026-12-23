namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Lê enum pelo nome, sem diferenciar caixa. <c>Enum.TryParse</c> aceitaria "5" e o trataria como um valor.
/// </summary>
internal static class EnumNames
{
    public static TEnum? Parse<TEnum>(string? name) where TEnum : struct, Enum =>
        Enum.GetValues<TEnum>()
            .Select(value => (TEnum?)value)
            .FirstOrDefault(value => string.Equals(value.ToString(), name?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Hint<TEnum>() where TEnum : struct, Enum =>
        $"Use um destes valores: {string.Join(", ", Enum.GetNames<TEnum>())}.";
}
