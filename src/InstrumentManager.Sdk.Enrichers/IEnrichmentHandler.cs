namespace InstrumentManager.Sdk.Enrichers;

/// <summary>
/// The rules of one enrichment type. A type without a handler uses the generic one: the schema validates it and the
/// content is stored as it came.
/// </summary>
public interface IEnrichmentHandler
{
    /// <summary>Name of the <c>EnrichmentType</c> in the Registry.</summary>
    string Type { get; }

    /// <summary>Runs after the schema, only for content that it accepts. Pure: no I/O and no clock.</summary>
    ValidationResult Validate(EnrichmentItem item, EnrichmentContext context);

    /// <summary>
    /// Makes the item take effect, in the transaction that changes its state and queues its event. For a
    /// <c>Close</c>, takes the content away.
    /// </summary>
    Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction transaction, CancellationToken cancellationToken);
}
