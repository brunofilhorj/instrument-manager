using System.Text.Json;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>Para quem a issue é atribuída. Quem atribui vem do token.</summary>
public sealed record AssignIssueRequest(string? Assignee);

/// <summary>
/// Decisão da issue: um claim em disputa ou um valor informado, com validade opcional.
/// Conflito de identidade usa <see cref="TargetInstrumentId"/> ou <see cref="Decision"/> <c>CreateInstrument</c>, quando
/// a issue permite, e o <see cref="QuarantineId"/> da linha que o curador viu. Quem decide vem do token.
/// Item em aprovação usa <see cref="Decision"/> (<c>Approve</c> ou <c>Decline</c>, que pede <see cref="Reason"/>) e o
/// <see cref="EnrichmentItemId"/> que o curador viu.
/// </summary>
public sealed record DecideIssueRequest(
    string? ClaimId,
    JsonElement? Value,
    DateOnly? ValidTo,
    string? TargetInstrumentId,
    string? Decision = null,
    string? EnrichmentItemId = null,
    string? Reason = null,
    string? QuarantineId = null);

/// <summary>A mesma decisão para vários itens em aprovação. Cada um tem o próprio resultado.</summary>
public sealed record DecideApprovalsRequest(string? Decision, string? Reason, IReadOnlyList<ApprovalSelection>? Items);

public sealed record ApprovalSelection(Guid IssueId, string? EnrichmentItemId);

/// <param name="Code">O código do erro; ausente quando a decisão foi gravada.</param>
public sealed record ApprovalResult(Guid IssueId, bool Decided, string? Code = null, string? Message = null);

/// <summary>
/// O corpo só é obrigatório em conflito de identidade, com o <see cref="QuarantineId"/> da linha que o curador viu.
/// Quem descarta vem do token.
/// </summary>
public sealed record DismissIssueRequest(string? QuarantineId = null);
