using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Enrichment.Handlers;

/// <summary>The generic handler: the schema is the whole validation and the content is stored as it came.</summary>
public sealed class FacetHandler(string type) : IEnrichmentHandler
{
    public string Type => type;

    public ValidationResult Validate(EnrichmentItem item, EnrichmentContext context) => ValidationResult.Valid;

    public Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return transaction.StoreFacetAsync(item, cancellationToken);
    }
}
