using System.Text.Json;

namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>
/// Corpo da proposta de versão: o conteúdo do tipo de configuração em JSON e o motivo.
/// <see cref="EffectiveFrom"/> nulo ativa na aprovação. O autor vem do token.
/// </summary>
public sealed record ProposeVersionRequest(
    JsonElement Content,
    string? Reason,
    DateTimeOffset? EffectiveFrom = null);
