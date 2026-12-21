using System.Text.Json;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>Para quem a issue é atribuída. Quem atribui vem do token.</summary>
public sealed record AssignIssueRequest(string? Assignee);

/// <summary>
/// Decisão da issue: um claim em disputa ou um valor informado, com validade opcional.
/// Conflito de identidade usa <see cref="TargetInstrumentId"/>. Quem decide vem do token.
/// </summary>
public sealed record DecideIssueRequest(
    string? ClaimId,
    JsonElement? Value,
    DateOnly? ValidTo,
    string? TargetInstrumentId);

/// <summary>O descarte não tem corpo: quem descarta vem do token.</summary>
public sealed record DismissIssueRequest;
