namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Retenções configuradas no Registry: lotes do Landing por fonte, candidates aplicados na
/// <c>candidate_inbox</c> e mensagens publicadas na <c>outbox</c>. Zero guarda tudo.
/// </summary>
public sealed record RetentionPolicy
{
    public RetentionPolicy(IReadOnlyList<SourceRetention> sources, int candidateInboxDays, int outboxDays)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var repeated = sources.GroupBy(source => source.SourceId, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (repeated is not null)
            throw new ArgumentException($"Retenção repetida para a fonte '{repeated.Key}'.", nameof(sources));

        Sources = sources;
        CandidateInboxDays = RetentionDays.NonNegative(candidateInboxDays, nameof(candidateInboxDays));
        OutboxDays = RetentionDays.NonNegative(outboxDays, nameof(outboxDays));
    }

    public IReadOnlyList<SourceRetention> Sources { get; }

    public int CandidateInboxDays { get; }

    public int OutboxDays { get; }

    /// <summary>Retenção da fonte; fonte sem configuração guarda todos os lotes.</summary>
    public SourceRetention ForSource(string sourceId) =>
        Sources.FirstOrDefault(source => string.Equals(source.SourceId, sourceId, StringComparison.Ordinal))
        ?? SourceRetention.KeepAll(sourceId);
}
