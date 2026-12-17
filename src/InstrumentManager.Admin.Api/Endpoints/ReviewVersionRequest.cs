namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>
/// Corpo da aprovação ou rejeição: quem revisa e o motivo (obrigatório para rejeitar).
/// O revisor vem no corpo até a autenticação (T-27).
/// </summary>
public sealed record ReviewVersionRequest(string? Reviewer, string? Reason = null);
