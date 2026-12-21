namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Fonte atrasada: o último lote passou do SLA de frescor do perfil, medido em tempo de dia útil.
/// Sem lote, a fonte com SLA está atrasada. Sem SLA no perfil, nunca está.
/// </summary>
public static class SourceFreshness
{
    public static bool IsOverdue(DateTimeOffset? lastBatchAt, TimeSpan? freshnessSla, DateTimeOffset asOf)
    {
        if (freshnessSla is null)
            return false;
        if (freshnessSla <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(freshnessSla), freshnessSla, "SLA de frescor deve ser positivo.");
        if (lastBatchAt is null)
            return true;

        return BusinessCalendar.Elapsed(lastBatchAt.Value, asOf) > freshnessSla.Value;
    }
}
