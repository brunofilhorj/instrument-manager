using System.Text.Json;

namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>
/// Corpo da proposta de versão: o conteúdo do tipo de configuração em JSON, quem propõe e por quê.
/// <see cref="EffectiveFrom"/> nulo ativa na aprovação. O autor vem no corpo até a autenticação (T-27).
/// </summary>
public sealed record ProposeVersionRequest(
    JsonElement Content,
    string? Author,
    string? Reason,
    DateTimeOffset? EffectiveFrom = null);
