using InstrumentManager.Contracts;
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

    /// <summary>Texto que a Admin.Web mostra; vai em português, como o resto da tela (decisão 27).</summary>
    private static string Subject(Issue issue, EscalationStage stage)
    {
        var what = issue.Category is DqCategory.EnrichmentApproval
            ? $"Aprovação de {issue.InstrumentId}"
            : $"Conflito em {issue.Path} de {issue.InstrumentName ?? issue.InstrumentId}";
        return stage switch
        {
            EscalationStage.Warning => $"{what}: prazo de aviso do SLA atingido.",
            EscalationStage.Owner => $"{what}: prazo do responsável atingido; a issue precisa de dono.",
            EscalationStage.Alert => $"{what}: prazo de alerta do SLA atingido.",
            _ => $"{what}: etapa {stage} do SLA atingida.",
        };
    }
}
