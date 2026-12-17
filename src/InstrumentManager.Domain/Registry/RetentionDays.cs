namespace InstrumentManager.Domain.Registry;

/// <summary>Convenção dos prazos de retenção: dias inteiros, com zero significando guardar tudo.</summary>
internal static class RetentionDays
{
    public const int KeepAll = 0;

    public static int NonNegative(int days, string name) =>
        days >= 0
            ? days
            : throw new ArgumentOutOfRangeException(name, days, "A retenção não pode ser negativa.");
}
