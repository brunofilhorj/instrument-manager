using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Enrichment;

/// <summary>
/// Decides what happens to a validated item. The mode of the source comes before the policy, and the policy never
/// saves an invalid item.
/// </summary>
public static class EnrichmentDecider
{
    /// <param name="approval">From <see cref="EnrichmentPolicy.ApprovalFor"/>, which already looks at the operation.</param>
    public static EnrichmentDecision Decide(SourceMode mode, ApprovalMode approval, EnrichmentValidity validity)
    {
        var expected = UnderPolicy(approval, validity);
        return new EnrichmentDecision(
            mode switch
            {
                SourceMode.Active => expected,
                SourceMode.Shadow => EnrichmentAction.RecordOnly,
                SourceMode.Off => EnrichmentAction.Discard,
                _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown source mode."),
            },
            expected);
    }

    private static EnrichmentAction UnderPolicy(ApprovalMode approval, EnrichmentValidity validity) =>
        (validity, approval) switch
        {
            (EnrichmentValidity.Invalid, _) => EnrichmentAction.Reject,
            (_, ApprovalMode.Manual) => EnrichmentAction.RequestApproval,
            (EnrichmentValidity.Valid, ApprovalMode.Automatic or ApprovalMode.ManualOnException) => EnrichmentAction.Apply,
            (EnrichmentValidity.Suspect, ApprovalMode.Automatic) => EnrichmentAction.Reject,
            (EnrichmentValidity.Suspect, ApprovalMode.ManualOnException) => EnrichmentAction.RequestApproval,
            _ => throw new ArgumentOutOfRangeException(nameof(approval), (validity, approval), "Unknown validity or approval."),
        };
}
