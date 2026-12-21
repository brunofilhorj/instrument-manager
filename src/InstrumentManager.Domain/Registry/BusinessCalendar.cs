namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Dias úteis da Fase 1: segunda a sexta, em UTC. Feriados entram na Fase 2 com o calendário de pregão.
/// Prazos em dias inteiros avançam só em dia útil; prazos em horas usam o relógio.
/// </summary>
public static class BusinessCalendar
{
    public static bool IsBusinessDay(DateTimeOffset instant) =>
        instant.UtcDateTime.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    /// <summary>Instante em que o prazo vence, a partir de <paramref name="start"/>.</summary>
    public static DateTimeOffset Deadline(DateTimeOffset start, TimeSpan after)
    {
        if (after <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(after), after, "Prazo deve ser positivo.");

        return IsWholeDays(after)
            ? AddBusinessDays(start, (int)after.TotalDays)
            : start + after;
    }

    /// <summary>Tempo decorrido sem contar sábado e domingo.</summary>
    public static TimeSpan Elapsed(DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from)
            return TimeSpan.Zero;

        var elapsed = TimeSpan.Zero;
        var cursor = from;
        while (cursor < to)
        {
            var sliceEnd = NextUtcMidnight(cursor);
            if (sliceEnd > to)
                sliceEnd = to;
            if (IsBusinessDay(cursor))
                elapsed += sliceEnd - cursor;
            cursor = sliceEnd;
        }

        return elapsed;
    }

    public static DateTimeOffset AddBusinessDays(DateTimeOffset start, int days)
    {
        if (days < 0)
            throw new ArgumentOutOfRangeException(nameof(days), days, "Dias úteis não podem ser negativos.");

        var current = start;
        var remaining = days;
        while (remaining > 0)
        {
            current = current.AddDays(1);
            if (IsBusinessDay(current))
                remaining--;
        }

        return current;
    }

    private static bool IsWholeDays(TimeSpan after) =>
        after >= TimeSpan.FromDays(1) && after.Ticks % TimeSpan.TicksPerDay == 0;

    private static DateTimeOffset NextUtcMidnight(DateTimeOffset instant)
    {
        var utc = instant.UtcDateTime;
        var next = new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(1);
        return new DateTimeOffset(next, TimeSpan.Zero);
    }
}
