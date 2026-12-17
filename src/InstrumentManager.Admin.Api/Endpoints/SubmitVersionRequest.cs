namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>Corpo do envio para aprovação: quem envia. Vem no corpo até a autenticação (T-27).</summary>
public sealed record SubmitVersionRequest(string? Actor);
