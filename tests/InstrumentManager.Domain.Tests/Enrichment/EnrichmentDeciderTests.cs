using InstrumentManager.Domain.Enrichment;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Enrichment;

public sealed class EnrichmentDeciderTests
{
    /// <summary>Table 4.2 of the requirements, cell by cell.</summary>
    public static TheoryData<ApprovalMode, EnrichmentValidity, EnrichmentAction> Table => new()
    {
        { ApprovalMode.Automatic, EnrichmentValidity.Valid, EnrichmentAction.Apply },
        { ApprovalMode.Automatic, EnrichmentValidity.Suspect, EnrichmentAction.Reject },
        { ApprovalMode.Automatic, EnrichmentValidity.Invalid, EnrichmentAction.Reject },
        { ApprovalMode.ManualOnException, EnrichmentValidity.Valid, EnrichmentAction.Apply },
        { ApprovalMode.ManualOnException, EnrichmentValidity.Suspect, EnrichmentAction.RequestApproval },
        { ApprovalMode.ManualOnException, EnrichmentValidity.Invalid, EnrichmentAction.Reject },
        { ApprovalMode.Manual, EnrichmentValidity.Valid, EnrichmentAction.RequestApproval },
        { ApprovalMode.Manual, EnrichmentValidity.Suspect, EnrichmentAction.RequestApproval },
        { ApprovalMode.Manual, EnrichmentValidity.Invalid, EnrichmentAction.Reject },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Active_source_follows_the_policy(ApprovalMode approval, EnrichmentValidity validity, EnrichmentAction expected) =>
        Assert.Equal(new EnrichmentDecision(expected, expected), EnrichmentDecider.Decide(SourceMode.Active, approval, validity));

    [Theory]
    [MemberData(nameof(Table))]
    public void Shadow_only_records_what_would_happen(ApprovalMode approval, EnrichmentValidity validity, EnrichmentAction expected) =>
        Assert.Equal(
            new EnrichmentDecision(EnrichmentAction.RecordOnly, expected),
            EnrichmentDecider.Decide(SourceMode.Shadow, approval, validity));

    [Theory]
    [MemberData(nameof(Table))]
    public void Off_discards_whatever_the_policy_says(ApprovalMode approval, EnrichmentValidity validity, EnrichmentAction expected) =>
        Assert.Equal(
            new EnrichmentDecision(EnrichmentAction.Discard, expected),
            EnrichmentDecider.Decide(SourceMode.Off, approval, validity));

    [Fact]
    public void Only_the_designed_changes_of_state_are_allowed()
    {
        (EnrichmentState, EnrichmentState)[] allowed =
        [
            (EnrichmentState.Received, EnrichmentState.Applied),
            (EnrichmentState.Received, EnrichmentState.PendingApproval),
            (EnrichmentState.Received, EnrichmentState.Rejected),
            (EnrichmentState.Received, EnrichmentState.ShadowRecorded),
            (EnrichmentState.PendingApproval, EnrichmentState.Applied),
            (EnrichmentState.PendingApproval, EnrichmentState.Declined),
            (EnrichmentState.PendingApproval, EnrichmentState.Superseded),
        ];
        var states = Enum.GetValues<EnrichmentState>();

        var actual = states.SelectMany(from => states.Where(to => EnrichmentStates.CanMove(from, to)).Select(to => (from, to)));

        Assert.Equal(allowed.Order(), actual.Order());
    }

    [Theory]
    [InlineData(EnrichmentAction.Apply, EnrichmentState.Applied)]
    [InlineData(EnrichmentAction.RequestApproval, EnrichmentState.PendingApproval)]
    [InlineData(EnrichmentAction.Reject, EnrichmentState.Rejected)]
    [InlineData(EnrichmentAction.RecordOnly, EnrichmentState.ShadowRecorded)]
    public void Every_action_leads_a_received_item_to_an_allowed_state(EnrichmentAction action, EnrichmentState state)
    {
        Assert.Equal(state, EnrichmentStates.After(action));
        Assert.True(EnrichmentStates.CanMove(EnrichmentState.Received, state));
    }

    [Fact]
    public void A_discarded_item_has_no_state() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EnrichmentStates.After(EnrichmentAction.Discard));
}
