using System.Data.Common;

namespace InstrumentManager.Sdk.Enrichers;

/// <summary>
/// What a handler may write when an item is applied. Everything is committed together with the state of the item, or
/// not at all.
/// </summary>
public interface IEnrichmentTransaction
{
    /// <summary>For the tables that belong to the type.</summary>
    DbConnection Connection { get; }

    DbTransaction Transaction { get; }

    /// <summary>
    /// Stores the content beside each instrument of the item, to be read with <c>include=</c>. A <c>Close</c> removes
    /// it, and an item older than what is stored changes nothing.
    /// </summary>
    Task StoreFacetAsync(EnrichmentItem item, CancellationToken cancellationToken);

    /// <param name="eventId">For an id that has to be the same if the item is applied again. Without it, a new one.</param>
    Task EnqueueAsync<T>(string eventType, string subject, T payload, CancellationToken cancellationToken, string? eventId = null);
}
