namespace InstrumentManager.Quality.Issues;

/// <summary>Resultado de atribuir, decidir ou descartar. A falha esperada não grava nada.</summary>
public sealed record IssueCommandResult(IssueDetail? Detail, IssueError? Error)
{
    public bool IsSuccess => Error is null && Detail is not null;

    public static IssueCommandResult Ok(IssueDetail detail) => new(detail, null);

    public static IssueCommandResult Fail(IssueError error) => new(null, error);
}
