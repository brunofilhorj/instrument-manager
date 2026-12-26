using System.Text.Json;
using InstrumentManager.Contracts;

namespace InstrumentManager.Quality.Issues;

/// <summary>Regras do ciclo Open → Assigned → Resolved ou Dismissed, sem I/O. Só o responsável decide ou descarta.</summary>
public static class IssueWorkflow
{
    public static IssueError? Assign(IssueStatus status, string? actor, string? assignee)
    {
        if (string.IsNullOrWhiteSpace(actor))
            return IssueError.MissingField(nameof(actor));
        if (string.IsNullOrWhiteSpace(assignee))
            return IssueError.MissingField(nameof(assignee));

        return status is IssueStatus.Open or IssueStatus.Assigned
            ? null
            : IssueError.InvalidTransition(status, IssueStatus.Assigned);
    }

    public static IssueWorkflowResult Decide(Issue issue, CurationChoice choice)
    {
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(choice);

        if (string.IsNullOrWhiteSpace(choice.Actor))
            return IssueWorkflowResult.Fail(IssueError.MissingField(nameof(choice.Actor)));
        if (issue.Status is not (IssueStatus.Open or IssueStatus.Assigned))
            return IssueWorkflowResult.Fail(IssueError.InvalidTransition(issue.Status, IssueStatus.Resolved));
        if (!IsAssignee(issue, choice.Actor))
            return IssueWorkflowResult.Fail(IssueError.NotAssigned(issue.Assignee));

        return issue.Category switch
        {
            DqCategory.Field => FieldDecision(issue, choice),
            DqCategory.Identity => IdentityDecision(issue, choice),
            DqCategory.EnrichmentApproval => ApprovalDecision(issue, choice),
            _ => IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                $"Categoria {issue.Category} não se resolve escolhendo claim ou valor.")),
        };
    }

    /// <summary>
    /// Descartar encerra a issue. Só o conflito de identidade e a referência pendente publicam <c>dq.resolved</c>:
    /// o Normalizer precisa saber que a quarentena foi dispensada, ou que o item não espera mais o instrumento.
    /// </summary>
    /// <param name="quarantineId">A linha que o curador viu; obrigatória em conflito de identidade.</param>
    public static IssueWorkflowResult Dismiss(Issue issue, string? actor, string? quarantineId = null)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (string.IsNullOrWhiteSpace(actor))
            return IssueWorkflowResult.Fail(IssueError.MissingField(nameof(actor)));
        if (issue.Status is not (IssueStatus.Open or IssueStatus.Assigned))
            return IssueWorkflowResult.Fail(IssueError.InvalidTransition(issue.Status, IssueStatus.Dismissed));
        if (!IsAssignee(issue, actor))
            return IssueWorkflowResult.Fail(IssueError.NotAssigned(issue.Assignee));
        if (issue.Category is DqCategory.EnrichmentApproval)
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision("Item em aprovação é aprovado ou recusado, não descartado."));
        if (issue.Category is DqCategory.Identity && CheckLine(issue, quarantineId) is { } replaced)
            return IssueWorkflowResult.Fail(replaced);

        return IssueWorkflowResult.Ok(new CurationOutcome(
            IssueStatus.Dismissed,
            IssueDecisions.Dismiss,
            WinningClaimId: "",
            Value: null,
            ValidTo: null,
            TargetInstrumentId: null,
            Publish: issue.Category is DqCategory.Identity or DqCategory.PendingReference));
    }

    private static IssueWorkflowResult FieldDecision(Issue issue, CurationChoice choice)
    {
        if (choice.TargetInstrumentId is not null)
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                "Conflito de campo não escolhe instrumento."));

        var claimId = BlankToNull(choice.ClaimId);
        var value = CopyValue(choice.Value);
        if (claimId is not null && value is not null)
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                "Escolha um claim ou informe um valor."));
        if (claimId is null && value is null)
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                "Escolha um claim ou informe um valor."));

        if (claimId is not null && !HasClaim(issue, claimId))
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                $"Claim '{claimId}' não está no conflito."));

        return IssueWorkflowResult.Ok(new CurationOutcome(
            IssueStatus.Resolved,
            claimId is null ? IssueDecisions.InformValue : IssueDecisions.ChooseClaim,
            claimId ?? "",
            value,
            choice.ValidTo,
            TargetInstrumentId: null,
            Publish: true));
    }

    private static IssueWorkflowResult IdentityDecision(Issue issue, CurationChoice choice)
    {
        if (BlankToNull(choice.ClaimId) is not null || CopyValue(choice.Value) is not null || choice.ValidTo is not null)
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                "Conflito de identidade escolhe o instrumento alvo."));

        if (CheckLine(issue, choice.QuarantineId) is { } replaced)
            return IssueWorkflowResult.Fail(replaced);

        var target = BlankToNull(choice.TargetInstrumentId);
        if (choice.Decision == IssueDecisions.CreateInstrument)
            return NewInstrumentDecision(issue, target);
        if (target is null)
            return IssueWorkflowResult.Fail(IssueError.MissingField(nameof(choice.TargetInstrumentId)));
        if (!HasClaim(issue, target))
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                $"Instrumento '{target}' não está no conflito."));

        return IssueWorkflowResult.Ok(new CurationOutcome(
            IssueStatus.Resolved,
            IssueDecisions.AssignInstrument,
            WinningClaimId: "",
            Value: null,
            ValidTo: null,
            target,
            Publish: true));
    }

    private static IssueWorkflowResult NewInstrumentDecision(Issue issue, string? target)
    {
        if (target is not null)
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision("Outro instrumento não tem instrumento alvo."));
        if (!issue.CanCreateInstrument)
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                "Neste conflito a linha usa identificadores de um instrumento existente e não pode ser outro."));

        return IssueWorkflowResult.Ok(new CurationOutcome(
            IssueStatus.Resolved,
            IssueDecisions.CreateInstrument,
            WinningClaimId: "",
            Value: null,
            ValidTo: null,
            TargetInstrumentId: null,
            Publish: true));
    }

    private static IssueWorkflowResult ApprovalDecision(Issue issue, CurationChoice choice)
    {
        var itemId = BlankToNull(choice.EnrichmentItemId);
        if (itemId is null)
            return IssueWorkflowResult.Fail(IssueError.MissingField(nameof(choice.EnrichmentItemId)));
        if (choice.Decision is not (IssueDecisions.Approve or IssueDecisions.Decline))
            return IssueWorkflowResult.Fail(IssueError.InvalidDecision(
                $"Item em aprovação aceita {IssueDecisions.Approve} ou {IssueDecisions.Decline}."));

        var reason = BlankToNull(choice.Reason);
        if (choice.Decision == IssueDecisions.Decline && reason is null)
            return IssueWorkflowResult.Fail(IssueError.MissingField(nameof(choice.Reason)));
        if (itemId != issue.EnrichmentItemId)
            return IssueWorkflowResult.Fail(IssueError.ItemReplaced());

        return IssueWorkflowResult.Ok(new CurationOutcome(
            IssueStatus.Resolved,
            choice.Decision,
            WinningClaimId: "",
            Value: null,
            ValidTo: null,
            TargetInstrumentId: null,
            Publish: true,
            reason));
    }

    /// <summary>A issue acompanha o conflito mais recente do instrumento: a decisão só vale para a linha que o curador viu.</summary>
    private static IssueError? CheckLine(Issue issue, string? quarantineId)
    {
        var seen = BlankToNull(quarantineId);
        if (seen is null)
            return IssueError.MissingField(nameof(CurationChoice.QuarantineId));

        return seen == issue.QuarantineId ? null : IssueError.LineReplaced();
    }

    private static bool IsAssignee(Issue issue, string actor) =>
        string.Equals(issue.Assignee, actor.Trim(), StringComparison.Ordinal);

    private static bool HasClaim(Issue issue, string claimId) =>
        issue.Claims.Any(claim => claim.ClaimId == claimId);

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static JsonElement? CopyValue(JsonElement? value)
    {
        if (value is not { } element)
            return null;
        if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return null;

        return element.Clone();
    }
}

/// <param name="Decision">Para item em aprovação e para dizer que a linha é outro instrumento; no resto os demais campos dizem a decisão.</param>
/// <param name="EnrichmentItemId">O item que o curador viu.</param>
/// <param name="QuarantineId">A linha em quarentena que o curador viu, em conflito de identidade.</param>
public sealed record CurationChoice(
    string? Actor,
    string? ClaimId,
    JsonElement? Value,
    DateOnly? ValidTo,
    string? TargetInstrumentId,
    string? Decision = null,
    string? EnrichmentItemId = null,
    string? Reason = null,
    string? QuarantineId = null);

public sealed record CurationOutcome(
    IssueStatus Status,
    string Decision,
    string WinningClaimId,
    JsonElement? Value,
    DateOnly? ValidTo,
    string? TargetInstrumentId,
    bool Publish,
    string? Reason = null);

public sealed record IssueWorkflowResult(CurationOutcome? Outcome, IssueError? Error)
{
    public bool IsSuccess => Error is null;

    public static IssueWorkflowResult Ok(CurationOutcome outcome) => new(outcome, null);

    public static IssueWorkflowResult Fail(IssueError error) => new(null, error);
}
