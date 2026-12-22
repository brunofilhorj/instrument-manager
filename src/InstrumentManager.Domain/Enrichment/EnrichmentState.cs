namespace InstrumentManager.Domain.Enrichment;

/// <summary>Where an item is in the pipeline. Only Received and PendingApproval can still change.</summary>
public enum EnrichmentState
{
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
