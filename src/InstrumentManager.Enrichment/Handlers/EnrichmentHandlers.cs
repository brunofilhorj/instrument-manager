using InstrumentManager.Domain.Registry;
using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Enrichment.Handlers;

/// <summary>Finds the handler of a type. Two handlers for the same type stop the host at startup.</summary>
public sealed class EnrichmentHandlers(IEnumerable<IEnrichmentHandler> handlers)
{
    private readonly Dictionary<string, IEnrichmentHandler> _byType =
        handlers.ToDictionary(handler => handler.Type, StringComparer.OrdinalIgnoreCase);

    public IEnrichmentHandler For(EnrichmentType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return _byType.GetValueOrDefault(type.Name) ?? Generic(type);
    }

    private static IEnrichmentHandler Generic(EnrichmentType type) =>
        type.Destination is EnrichmentDestination.Claims ? new ClaimsHandler(type.Name) : new FacetHandler(type.Name);
}
