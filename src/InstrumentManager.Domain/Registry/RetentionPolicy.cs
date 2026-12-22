namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Retenções configuradas no Registry: lotes do Landing por fonte, candidates aplicados na
/// <c>candidate_inbox</c> e mensagens publicadas na <c>outbox</c>. Zero guarda tudo.
/// </summary>
public sealed record RetentionPolicy
{
    public RetentionPolicy(IReadOnlyList<SourceRetention> sources, DefaultRetention defaultRetention, int candidateInboxDays, int outboxDays)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(defaultRetention);
        var repeated = sources.GroupBy(source => source.SourceId, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (repeated is not null)
            throw new ArgumentException($"Retenção repetida para a fonte '{repeated.Key}'.", nameof(sources));

        Sources = sources;
        DefaultRetention = defaultRetention;
        CandidateInboxDays = RetentionDays.NonNegative(candidateInboxDays, nameof(candidateInboxDays));
        OutboxDays = RetentionDays.NonNegative(outboxDays, nameof(outboxDays));
    }

    public IReadOnlyList<SourceRetention> Sources { get; }

    /// <summary>Vale para fonte sem entrada em <see cref="Sources"/>.</summary>
    public DefaultRetention DefaultRetention { get; }

    public int CandidateInboxDays { get; }

    public int OutboxDays { get; }

    /// <summary>Retenção da fonte, ou a padrão se ela não tem entrada própria.</summary>
    public SourceRetention ForSource(string sourceId) =>
        Sources.FirstOrDefault(source => string.Equals(source.SourceId, sourceId, StringComparison.Ordinal))
        ?? DefaultRetention.For(sourceId);
}
