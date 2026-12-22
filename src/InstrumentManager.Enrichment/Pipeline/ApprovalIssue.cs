using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Enrichment.Pipeline;

/// <summary>
/// The events that open and close the approval in the curation queue. The key of the item goes as
/// <c>InstrumentId</c> and the type as <c>Path</c>, so there is one open issue per key.
/// </summary>
internal static class ApprovalIssue
{
    /// <summary>The disputed claims are the item, first, and the content in effect, when there is one.</summary>
    /// <param name="waiting">How many other observations of the series wait for the same decision.</param>
    public static DqConflictDetected Opened(EnrichmentType type, StoredItem pending, StoredItem? applied, long waiting)
    {
        var item = pending.Item;
        return new DqConflictDetected(
            item.Key,
            item.Type,
            applied is null ? [Describe(item)] : [Describe(item), Describe(applied.Item)],
            ReasonOf(pending, waiting),
            DqCategory.EnrichmentApproval,
            type.Criticality,
            SingleKind(item),
            EnrichmentItemId: item.ItemId.ToString());
    }

    public static DqConflictCleared Cleared(EnrichmentItem item) =>
        new(item.Key, item.Type, DqCategory.EnrichmentApproval, "O item deixou de valer antes da decisão.");

    /// <summary>The instruments and the operation are part of what the curator compares, not only the content.</summary>
    private static DisputedClaim Describe(EnrichmentItem item) =>
        new(
            item.ItemId.ToString(),
            item.SourceId,
            JsonSerializer.SerializeToElement(new
            {
                operation = item.Operation.ToString(),
                instrumentIds = item.InstrumentIds,
                payload = item.Payload,
            }));

    private static string ReasonOf(StoredItem pending, long waiting)
    {
        var reason = pending.Reasons.Count == 0 ? "A política pede aprovação." : string.Join(" ", pending.Reasons);
        return waiting switch
        {
            0 => reason,
            1 => $"{reason} Outra observação espera esta decisão.",
            _ => $"{reason} Pelo menos {waiting} outras observações esperam esta decisão.",
        };
    }

    private static string? SingleKind(EnrichmentItem item)
    {
        var kinds = item.References.Select(reference => reference.InstrumentKind).OfType<string>().Distinct().ToArray();
        return kinds.Length == 1 ? kinds[0] : null;
    }
}
