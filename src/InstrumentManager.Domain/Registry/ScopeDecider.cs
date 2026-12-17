namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Decide o modo de um claim da fonte pelo alvo mais específico que o cobre.
/// Especificidade: primeiro o prefixo de caminho mais longo, depois o alvo que cita a classe.
/// Empate entre alvos igualmente específicos fica com o modo mais restritivo (Off, depois Shadow),
/// para não ativar por engano. Sem alvo que cubra, Off.
/// </summary>
public static class ScopeDecider
{
    public static SourceMode Decide(SourceProfile profile, InstrumentKind kind, string path)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var covering = profile.Targets
            .Where(target => target.Covers(kind))
            .Select(target => (Target: target, MatchLength: target.MatchLength(path)))
            .Where(candidate => candidate.MatchLength is not null)
            .ToList();

        if (covering.Count == 0)
            return SourceMode.Off;

        return covering
            .OrderByDescending(candidate => candidate.MatchLength)
            .ThenBy(candidate => candidate.Target.CoversAllKinds)
            .ThenByDescending(candidate => Restrictiveness(candidate.Target.Mode))
            .First()
            .Target.Mode;
    }

    private static int Restrictiveness(SourceMode mode) => mode switch
    {
        SourceMode.Off => 2,
        SourceMode.Shadow => 1,
        _ => 0,
    };
}
