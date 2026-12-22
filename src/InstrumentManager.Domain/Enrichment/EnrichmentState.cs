namespace InstrumentManager.Domain.Enrichment;

/// <summary>Where an item is in the pipeline. Only Received and PendingApproval can still change.</summary>
public enum EnrichmentState
{
    /// <summary>Not decided yet. In a series, it waits for the decision about an earlier observation of the same key.</summary>
    Received,
    PendingApproval,
    Applied,

    /// <summary>Refused by the validation or by the policy.</summary>
    Rejected,

    /// <summary>Refused by a person.</summary>
    Declined,

    /// <summary>A newer item took its place while it waited for approval.</summary>
    Superseded,
    ShadowRecorded,
}
