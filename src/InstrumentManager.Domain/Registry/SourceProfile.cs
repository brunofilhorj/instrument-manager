namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Configuração de uma fonte no Registry: se cria instrumentos, que recortes afeta (e em que modo),
/// que aliases acrescenta, o SLA de frescor (o maior intervalo aceitável sem lote novo da fonte) e por quanto tempo
/// um item espera o instrumento que cita.
/// </summary>
public sealed record SourceProfile
{
    public static readonly TimeSpan DefaultPendingReferenceTtl = TimeSpan.FromDays(3);

    public SourceProfile(
        string sourceId,
        bool canCreateInstruments,
        IReadOnlyList<SourceTarget> targets,
        TimeSpan? freshnessSla = null,
        IReadOnlyList<IdentifierType>? aliasTypes = null,
        TimeSpan? pendingReferenceTtl = null)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (freshnessSla <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(freshnessSla), freshnessSla, "SLA de frescor deve ser positivo.");

        if (aliasTypes?.Any(type => !Enum.IsDefined(type)) == true)
            throw new ArgumentOutOfRangeException(nameof(aliasTypes), "Tipo de identificador desconhecido.");

        if (pendingReferenceTtl <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(pendingReferenceTtl), pendingReferenceTtl, "Prazo da referência pendente deve ser positivo.");

        SourceId = Guard.NotBlank(sourceId, nameof(sourceId));
        CanCreateInstruments = canCreateInstruments;
        Targets = targets;
        FreshnessSla = freshnessSla;
        AliasTypes = aliasTypes;
        PendingReferenceTtl = pendingReferenceTtl;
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

    /// <summary>
    /// Quanto um item espera o instrumento que cita antes de abrir uma issue. <c>null</c>: vale
    /// <see cref="DefaultPendingReferenceTtl"/>.
    /// </summary>
    public TimeSpan? PendingReferenceTtl { get; }

    /// <summary>
    /// Campo ativo de fonte que não é de cadastro passa pela esteira de enriquecimento, com aprovação, antes de virar claim.
    /// </summary>
    public bool ClaimsNeedEnrichment(SourceMode mode) => !CanCreateInstruments && mode is SourceMode.Active;

    public DateTimeOffset PendingDeadline(DateTimeOffset since) => since + (PendingReferenceTtl ?? DefaultPendingReferenceTtl);

    public bool CanAddAlias(IdentifierType type) => AliasTypes?.Contains(type) ?? CanCreateInstruments;
}
