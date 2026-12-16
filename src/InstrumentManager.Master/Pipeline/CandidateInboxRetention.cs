namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Prazo para apagar candidates já aplicados (<c>Master:CandidateInbox:RetentionDays</c>).
/// A inbox é transporte, não auditoria: o payload fica no Landing e o claim guarda o lote.
/// Na Fase 1 o valor passa para o Registry; o padrão do código vale se nada for configurado.
/// </summary>
public sealed record CandidateInboxRetention
{
    public const string ConfigurationKey = "Master:CandidateInbox:RetentionDays";

    public const int DefaultDays = 7;

    public CandidateInboxRetention(int days)
    {
        if (days < 0)
            throw new ArgumentOutOfRangeException(nameof(days), days, "A retenção não pode ser negativa.");

        Days = days;
    }

    /// <summary>Dias depois de <c>processed_at</c>. Zero desliga a limpeza e guarda tudo.</summary>
    public int Days { get; }

    public bool IsEnabled => Days > 0;

    public static CandidateInboxRetention From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var configured = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(configured))
            return new CandidateInboxRetention(DefaultDays);

        return int.TryParse(configured, out var days) && days >= 0
            ? new CandidateInboxRetention(days)
            : throw new InvalidOperationException($"{ConfigurationKey} '{configured}' inválido. Use um inteiro >= 0.");
    }
}
