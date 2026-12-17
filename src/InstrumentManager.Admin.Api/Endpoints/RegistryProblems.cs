using InstrumentManager.Admin.Api.Registry;

namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>
/// Converte a falha esperada do Registry em <c>ProblemDetails</c>, com o código estável em <c>code</c>.
/// Entrada inválida é 400, versão inexistente 404, quatro olhos 403 e transição fora de hora 409.
/// </summary>
public static class RegistryProblems
{
    public const string CodeExtension = "code";

    public static IResult For(RegistryError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Results.Problem(
            detail: error.Message,
            statusCode: StatusFor(error.Code),
            extensions: new Dictionary<string, object?> { [CodeExtension] = error.Code });
    }

    private static int StatusFor(string code) => code switch
    {
        RegistryError.VersionNotFoundCode => StatusCodes.Status404NotFound,
        RegistryError.FourEyesCode => StatusCodes.Status403Forbidden,
        RegistryError.InvalidTransitionCode or RegistryError.NotYetEffectiveCode => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };
}
