namespace InstrumentManager.Domain.Enrichment;

/// <summary>The allowed changes of state of an item.</summary>
public static class EnrichmentStates
{
    public static bool CanMove(EnrichmentState from, EnrichmentState to) => (from, to) switch
    {
        (EnrichmentState.Received,
            EnrichmentState.Applied or EnrichmentState.PendingApproval or EnrichmentState.Rejected or EnrichmentState.ShadowRecorded) => true,
        (EnrichmentState.PendingApproval,
            EnrichmentState.Applied or EnrichmentState.Declined or EnrichmentState.Superseded) => true,
        _ => false,
    };

    /// <summary>The state a received item goes to.</summary>
    public static EnrichmentState After(EnrichmentAction action) => action switch
    {
        EnrichmentAction.Apply => EnrichmentState.Applied,
        EnrichmentAction.RequestApproval => EnrichmentState.PendingApproval,
        EnrichmentAction.Reject => EnrichmentState.Rejected,
        EnrichmentAction.RecordOnly => EnrichmentState.ShadowRecorded,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "A discarded item has no state."),
    };
}
