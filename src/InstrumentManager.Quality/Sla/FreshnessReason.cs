using System.Globalization;

namespace InstrumentManager.Quality.Sla;

/// <summary>Motivo da issue de fonte atrasada, escrito para o curador: horário de Brasília e prazo por extenso.</summary>
public static class FreshnessReason
{
    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    public static string Describe(string sourceId, DateTimeOffset? lastBatchAt, TimeSpan freshnessSla)
    {
        var limit = $"O prazo é de até {Duration(freshnessSla)} sem arquivo novo, sem contar sábado e domingo.";
        if (lastBatchAt is not { } recorded)
            return $"Nenhum arquivo da fonte {sourceId} foi recebido até agora. {limit}";

        var local = TimeZoneInfo.ConvertTime(recorded, Brasilia);
        return string.Create(
            Portuguese,
            $"O último arquivo da fonte {sourceId} foi recebido em {local:dd/MM/yyyy} às {local:HH:mm} (horário de Brasília). {limit}");
    }

    private static string Duration(TimeSpan value)
    {
        var hours = (long)value.TotalHours;
        var parts = new List<string>(2);
        if (hours > 0)
            parts.Add(hours == 1 ? "1 hora" : $"{hours} horas");
        if (value.Minutes > 0 || hours == 0)
            parts.Add(value.Minutes == 1 ? "1 minuto" : $"{value.Minutes} minutos");
        return string.Join(" e ", parts);
    }
}
