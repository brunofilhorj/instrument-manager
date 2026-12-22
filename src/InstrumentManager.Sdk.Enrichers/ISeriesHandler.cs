namespace InstrumentManager.Sdk.Enrichers;

/// <summary>
/// For a type of shape <c>Series</c> that knows when an observation repeats one that a curator refused. Without it,
/// each refused observation says nothing about the next ones.
/// </summary>
public interface ISeriesHandler : IEnrichmentHandler
{
    /// <summary>For how long after the refusal the equivalent observations are refused without asking again.</summary>
    TimeSpan DeclineHoldsFor { get; }

    /// <summary>Pure. Only called for an observation that would need approval.</summary>
    bool IsEquivalent(EnrichmentItem declined, EnrichmentItem item);
}
