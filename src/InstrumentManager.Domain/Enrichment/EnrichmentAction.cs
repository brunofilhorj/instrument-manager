namespace InstrumentManager.Domain.Enrichment;

public enum EnrichmentAction
{
    Apply,
    RequestApproval,
    Reject,

    /// <summary>Shadow: records what would happen, without applying or asking.</summary>
    RecordOnly,

    /// <summary>Off: the item does not enter the pipeline.</summary>
    Discard,
}
