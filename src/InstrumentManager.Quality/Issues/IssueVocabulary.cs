using InstrumentManager.Contracts;

namespace InstrumentManager.Quality.Issues;

/// <summary>Decisão gravada na issue e, quando publicada, no <c>dq.resolved</c>.</summary>
public static class IssueDecisions
{
    public const string ChooseClaim = "ChooseClaim";

    public const string InformValue = "InformValue";

    public const string AssignInstrument = DqResolved.AssignInstrument;

    public const string CreateInstrument = DqResolved.CreateInstrument;

    public const string Dismiss = "Dismiss";

    public const string Approve = DqResolved.Approve;

    public const string Decline = DqResolved.Decline;

    /// <summary>O conflito deixou de existir, sem decisão de ninguém.</summary>
    public const string Cleared = "Cleared";
}

/// <summary>O que aconteceu com a issue. Cada ação vira uma linha de <c>issue_event</c>.</summary>
public static class IssueActions
{
    public const string Opened = "Opened";

    public const string ConflictObserved = "ConflictObserved";

    public const string Assigned = "Assigned";

    public const string Resolved = "Resolved";

    public const string Dismissed = "Dismissed";

    public const string Escalated = "Escalated";
}

public static class IssueActors
{
    public const string System = "system";
}
