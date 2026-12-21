using InstrumentManager.Domain.Registry;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Notifications;

namespace InstrumentManager.Quality.Sla;

/// <summary>
/// Destinatários da etapa: o papel <c>curator</c> vira o usuário atribuído, quando houver.
/// Os demais nomes da <see cref="EscalationStep"/> são papéis conhecidos ou usuários.
/// </summary>
internal static class SlaRecipients
{
    private static readonly HashSet<string> Roles = new(StringComparer.OrdinalIgnoreCase)
    {
        "reader",
        RegistryDefaults.CuratorRole,
        RegistryDefaults.ApproverRole,
        "admin",
    };

    public static IReadOnlyList<NotificationDraft> DraftsFor(Issue issue, EscalationStep step)
    {
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(step);

        var drafts = new List<NotificationDraft>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var recipient in step.Recipients)
        {
            var draft = DraftFor(issue, step.Stage, recipient);
            var key = draft.RecipientUser is { } user ? "user:" + user : "role:" + draft.RecipientRole;
            if (seen.Add(key))
                drafts.Add(draft);
        }

        return drafts;
    }

    private static NotificationDraft DraftFor(Issue issue, EscalationStage stage, string recipient)
    {
        var subject = Subject(issue, stage);
        if (string.Equals(recipient, RegistryDefaults.CuratorRole, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(issue.Assignee))
            return new NotificationDraft(issue.Assignee, null, subject, issue.IssueId);

        return Roles.Contains(recipient)
            ? new NotificationDraft(null, recipient, subject, issue.IssueId)
            : new NotificationDraft(recipient, null, subject, issue.IssueId);
    }

    private static string Subject(Issue issue, EscalationStage stage) => stage switch
    {
        EscalationStage.Warning => $"Issue {issue.IssueId} reached the warning SLA stage.",
        EscalationStage.Owner => $"Issue {issue.IssueId} reached the owner SLA stage.",
        EscalationStage.Alert => $"Issue {issue.IssueId} reached the alert SLA stage.",
        _ => $"Issue {issue.IssueId} reached SLA stage {stage}.",
    };
}
