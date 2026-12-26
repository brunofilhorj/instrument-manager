namespace InstrumentManager.Quality.Issues;

/// <summary>Falha esperada da curadoria, com código estável para a API.</summary>
public sealed record IssueError(string Code, string Message)
{
    public const string NotFoundCode = "issue.not-found";

    public const string InvalidTransitionCode = "issue.invalid-transition";

    public const string InvalidDecisionCode = "issue.invalid-decision";

    public const string MissingFieldCode = "issue.missing-field";

    public const string InvalidFilterCode = "issue.invalid-filter";

    /// <summary>A issue passou a tratar de outro item depois que o curador a abriu.</summary>
    public const string ItemReplacedCode = "issue.item-replaced";

    /// <summary>Quem decide ou descarta não é o responsável pela issue.</summary>
    public const string NotAssignedCode = "issue.not-assigned";

    public static IssueError NotFound(Guid issueId) =>
        new(NotFoundCode, $"Issue '{issueId}' não encontrada.");

    public static IssueError InvalidTransition(IssueStatus from, IssueStatus to) =>
        new(InvalidTransitionCode, $"Transição de {from} para {to} não é permitida.");

    public static IssueError ItemReplaced() =>
        new(ItemReplacedCode, "A fonte enviou outro conteúdo depois que você abriu este item. Confira o atual antes de decidir.");

    public static IssueError LineReplaced() =>
        new(ItemReplacedCode, "A fonte enviou outra linha em conflito com este instrumento depois que você abriu a issue. Confira a atual antes de decidir.");

    public static IssueError NotAssigned(string? assignee) =>
        new(NotAssignedCode, assignee is null
            ? "Atribua a issue a você antes de decidir ou descartar."
            : $"A issue está com {assignee}. Assuma-a antes de decidir ou descartar.");

    public static IssueError InvalidDecision(string detail) =>
        new(InvalidDecisionCode, detail);

    public static IssueError MissingField(string field) =>
        new(MissingFieldCode, $"'{field}' é obrigatório.");

    public static IssueError InvalidFilter(string name, string value) =>
        new(InvalidFilterCode, $"Filtro '{name}' com valor '{value}' não é válido.");
}
