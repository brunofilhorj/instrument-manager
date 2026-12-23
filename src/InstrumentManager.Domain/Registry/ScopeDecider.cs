namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Decide o modo de um claim ou de um enriquecimento da fonte pelo alvo mais específico que o cobre.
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

    /// <summary>Modo de um campo para instrumentos de várias classes: o mais restritivo entre elas. Sem instrumento, Off.</summary>
    public static SourceMode DecideForAll(SourceProfile profile, IReadOnlyCollection<InstrumentKind> kinds, string path)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        return kinds.Count == 0 ? SourceMode.Off : kinds.Select(kind => Decide(profile, kind, path)).MaxBy(Restrictiveness);
    }

    /// <summary>Se algum alvo libera o tipo para ao menos uma classe. Não depende de saber os instrumentos do item.</summary>
    public static bool ReleasesEnrichment(SourceProfile profile, string type)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        return profile.Targets.Any(target => target.Mode is not SourceMode.Off && target.CoversEnrichment(type));
    }

    /// <summary>
    /// Modo de um enriquecimento. Com instrumentos de várias classes vale o modo mais restritivo entre elas; sem
    /// instrumento, só servem os alvos de todas as classes.
    /// </summary>
    public static SourceMode DecideEnrichment(SourceProfile profile, string type, IReadOnlyCollection<InstrumentKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentException.ThrowIfNullOrWhiteSpace(type);

        var covering = profile.Targets.Where(target => target.CoversEnrichment(type)).ToArray();
        return kinds.Count == 0
            ? MostSpecific(covering.Where(target => target.CoversAllKinds))
            : kinds.Select(kind => MostSpecific(covering.Where(target => target.Covers(kind)))).MaxBy(Restrictiveness);
    }

    private static SourceMode MostSpecific(IEnumerable<SourceTarget> covering) =>
        covering
            .OrderBy(target => target.CoversAllKinds)
            .ThenByDescending(target => Restrictiveness(target.Mode))
            .FirstOrDefault()?.Mode ?? SourceMode.Off;

    private static int Restrictiveness(SourceMode mode) => mode switch
    {
        SourceMode.Off => 2,
        SourceMode.Shadow => 1,
        _ => 0,
    };
}
