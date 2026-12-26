using InstrumentManager.Quality.Issues;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>
/// Converte a falha esperada da curadoria em <c>ProblemDetails</c>, com o código estável em <c>code</c>.
/// Issue inexistente é 404, transição fora de hora, item substituído ou issue de outro responsável é 409 e o resto é 400.
/// </summary>
public static class IssueProblems
{
    public const string CodeExtension = "code";

    public static IResult For(IssueError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Results.Problem(
            detail: error.Message,
            statusCode: StatusFor(error.Code),
            extensions: new Dictionary<string, object?> { [CodeExtension] = error.Code });
    }

    private static int StatusFor(string code) => code switch
    {
        IssueError.NotFoundCode => StatusCodes.Status404NotFound,
        IssueError.InvalidTransitionCode or IssueError.ItemReplacedCode or IssueError.NotAssignedCode => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };
}
