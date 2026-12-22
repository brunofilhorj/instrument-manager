namespace InstrumentManager.Domain;

internal static class Guard
{
    public static Guid NotEmpty(Guid value, string name) =>
        value == Guid.Empty
            ? throw new ArgumentException($"{name} vazio.", name)
            : value;

    public static string NotBlank(string value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{name} vazio.", name)
            : value;

    public static T Defined<T>(T value, string name)
        where T : struct, Enum =>
        Enum.IsDefined(value)
            ? value
            : throw new ArgumentOutOfRangeException(name, value, $"{name} desconhecido.");

    public static string? CnpjOrNull(string? value, string name)
    {
        if (value is null)
            return null;

        if (value.Length != 14 || !value.All(char.IsDigit))
            throw new ArgumentException($"{name} deve ter 14 dígitos.", name);

        return value;
    }

    public static int? PositiveOrNull(int? value, string name) =>
        value is null or > 0
            ? value
            : throw new ArgumentOutOfRangeException(name, value, $"{name} zero é desconhecido; use null.");

    public static decimal? PositiveOrNull(decimal? value, string name) =>
        value is null or > 0
            ? value
            : throw new ArgumentOutOfRangeException(name, value, $"{name} zero é desconhecido; use null.");

    public static int? NonNegativeOrNull(int? value, string name) =>
        value is null or >= 0
            ? value
            : throw new ArgumentOutOfRangeException(name, value, $"{name} negativo.");

    public static DateOnly? KnownDate(DateOnly? value, string name)
    {
        if (value is null)
            return null;

        if (value == UnknownDates.SqlMin || value == UnknownDates.FarFuture || value == UnknownDates.SentinelFuture)
            throw new ArgumentException($"{name} é sentinela de desconhecido; use null.", name);

        return value;
    }

    public static void Period(DateOnly? from, DateOnly? to, string toName)
    {
        if (from is not null && to is not null && to < from)
            throw new ArgumentException($"{toName} anterior a ValidFrom.", toName);
    }
}

internal static class UnknownDates
{
    public static readonly DateOnly SqlMin = new(1753, 1, 1);
    public static readonly DateOnly FarFuture = new(2999, 12, 31);
    public static readonly DateOnly SentinelFuture = new(9999, 12, 31);
}
