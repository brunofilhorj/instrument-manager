namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Configuração de uma fonte no Registry: se cria instrumentos, que recortes afeta (e em que modo),
/// que aliases acrescenta e o SLA de frescor, isto é, o maior intervalo aceitável sem lote novo da fonte.
/// </summary>
public sealed record SourceProfile
{
    public SourceProfile(
        string sourceId,
        bool canCreateInstruments,
        IReadOnlyList<SourceTarget> targets,
        TimeSpan? freshnessSla = null,
        IReadOnlyList<IdentifierType>? aliasTypes = null)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (freshnessSla <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(freshnessSla), freshnessSla, "SLA de frescor deve ser positivo.");

        if (aliasTypes?.Any(type => !Enum.IsDefined(type)) == true)
            throw new ArgumentOutOfRangeException(nameof(aliasTypes), "Tipo de identificador desconhecido.");

        SourceId = Guard.NotBlank(sourceId, nameof(sourceId));
        CanCreateInstruments = canCreateInstruments;
        Targets = targets;
        FreshnessSla = freshnessSla;
        AliasTypes = aliasTypes;
    }

    public string SourceId { get; }

    public bool CanCreateInstruments { get; }

    public IReadOnlyList<SourceTarget> Targets { get; }

    /// <summary><c>null</c>: a fonte não tem SLA de frescor.</summary>
    public TimeSpan? FreshnessSla { get; }

    /// <summary>
    /// Tipos de identificador que a fonte pode acrescentar a um instrumento que já existe. <c>null</c>: vale
    /// <see cref="CanCreateInstruments"/>. Lista vazia: nenhum. A criação de instrumento não depende deste campo.
    /// </summary>
    public IReadOnlyList<IdentifierType>? AliasTypes { get; }

    public bool CanAddAlias(IdentifierType type) => AliasTypes?.Contains(type) ?? CanCreateInstruments;
}
