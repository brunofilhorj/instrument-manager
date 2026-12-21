using System.Text.Json;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>Quem atribui e para quem. O autor vem no corpo até a autenticação (T-27).</summary>
public sealed record AssignIssueRequest(string? Actor, string? Assignee);

/// <summary>
/// Decisão da issue: um claim em disputa ou um valor informado, com validade opcional.
/// Conflito de identidade usa <see cref="TargetInstrumentId"/>.
/// </summary>
public sealed record DecideIssueRequest(
    string? Actor,
    string? ClaimId,
    JsonElement? Value,
    DateOnly? ValidTo,
    string? TargetInstrumentId);

/// <summary>Quem descarta a issue.</summary>
public sealed record DismissIssueRequest(string? Actor);
