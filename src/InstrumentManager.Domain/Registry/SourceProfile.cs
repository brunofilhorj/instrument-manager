namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Configuração de uma fonte no Registry: se cria instrumentos, que recortes afeta (e em que modo)
/// e o SLA de frescor, isto é, o maior intervalo aceitável sem lote novo da fonte.
/// </summary>
public sealed record SourceProfile
{
    public SourceProfile(
        string sourceId,
        bool canCreateInstruments,
        IReadOnlyList<SourceTarget> targets,
        TimeSpan? freshnessSla = null)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (freshnessSla <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(freshnessSla), freshnessSla, "SLA de frescor deve ser positivo.");

        SourceId = Guard.NotBlank(sourceId, nameof(sourceId));
        CanCreateInstruments = canCreateInstruments;
        Targets = targets;
        FreshnessSla = freshnessSla;
    }

    public string SourceId { get; }

    public bool CanCreateInstruments { get; }

    public IReadOnlyList<SourceTarget> Targets { get; }

    /// <summary><c>null</c>: a fonte não tem SLA de frescor.</summary>
    public TimeSpan? FreshnessSla { get; }
}
