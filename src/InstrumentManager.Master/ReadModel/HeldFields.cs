using InstrumentManager.Contracts;

namespace InstrumentManager.Master.ReadModel;

/// <summary>
/// Calcula quais campos seguem em Held depois de uma rodada de survivorship.
/// Um campo entra em Held quando a rodada o segura e sai quando uma rodada posterior o decide de outra forma.
/// </summary>
public static class HeldFields
{
    public static IReadOnlyList<string> Next(
        IEnumerable<string> previouslyHeld,
        IReadOnlyDictionary<string, ResolutionOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(previouslyHeld);
        ArgumentNullException.ThrowIfNull(outcomes);

        var held = new SortedSet<string>(previouslyHeld, StringComparer.Ordinal);
        foreach (var (path, outcome) in outcomes)
        {
            if (outcome == ResolutionOutcome.Held)
                held.Add(path);
            else
                held.Remove(path);
        }

        return held.ToArray();
    }
}
