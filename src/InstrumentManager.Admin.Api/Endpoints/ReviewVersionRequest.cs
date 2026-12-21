namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>
/// Corpo da aprovação ou rejeição: o motivo (obrigatório para rejeitar). O revisor vem do token.
/// </summary>
public sealed record ReviewVersionRequest(string? Reason = null);
