namespace InstrumentManager.Quality.Issues;

/// <summary>Falha esperada da curadoria, com código estável para a API.</summary>
public sealed record IssueError(string Code, string Message)
{
    public const string NotFoundCode = "issue.not-found";

    public const string InvalidTransitionCode = "issue.invalid-transition";

    public const string InvalidDecisionCode = "issue.invalid-decision";

    public const string MissingFieldCode = "issue.missing-field";

    public const string InvalidFilterCode = "issue.invalid-filter";

    public static IssueError NotFound(Guid issueId) =>
        new(NotFoundCode, $"Issue '{issueId}' não encontrada.");

    public static IssueError InvalidTransition(IssueStatus from, IssueStatus to) =>
        new(InvalidTransitionCode, $"Transição de {from} para {to} não é permitida.");

    public static IssueError InvalidDecision(string detail) =>
        new(InvalidDecisionCode, detail);

    public static IssueError MissingField(string field) =>
        new(MissingFieldCode, $"'{field}' é obrigatório.");

    public static IssueError InvalidFilter(string name, string value) =>
        new(InvalidFilterCode, $"Filtro '{name}' com valor '{value}' não é válido.");
}
