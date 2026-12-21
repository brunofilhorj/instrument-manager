using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Quality.Issues;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>
/// Fila de curadoria (requisito 7.2): listar com filtro, detalhe, atribuir, decidir e descartar.
/// A issue nasce do consumidor de <c>im.dq.v1</c>, não desta API.
/// </summary>
public static class IssueEndpoints
{
    public static IEndpointRouteBuilder MapIssueEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var issues = endpoints.MapGroup("/issues").RequireAuthorization(AuthPolicies.Curate);
        issues.MapGet("/", ListAsync).WithName("ListIssues")
            .Produces<IReadOnlyList<Issue>>().ProducesValidationProblem();
        issues.MapGet("/{issueId:guid}", GetAsync).WithName("GetIssue")
            .Produces<IssueDetail>().Produces(StatusCodes.Status404NotFound);
        issues.MapPost("/{issueId:guid}/assign", AssignAsync).WithName("AssignIssue")
            .Produces<IssueDetail>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        issues.MapPost("/{issueId:guid}/decide", DecideAsync).WithName("DecideIssue")
            .Produces<IssueDetail>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status409Conflict);
        issues.MapPost("/{issueId:guid}/dismiss", DismissAsync).WithName("DismissIssue")
            .Produces<IssueDetail>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        IssueStore store,
        string? status,
        string? category,
        string? criticality,
        string? instrumentId,
        string? path,
        string? assignee,
        CancellationToken cancellationToken)
    {
        if (!TryParse<IssueStatus>(status, nameof(status), out var parsedStatus, out var error)
            || !TryParse<DqCategory>(category, nameof(category), out var parsedCategory, out error)
            || !TryParse<Criticality>(criticality, nameof(criticality), out var parsedCriticality, out error))
            return IssueProblems.For(error!);

        var filter = new IssueFilter(
            parsedStatus,
            parsedCategory,
            parsedCriticality,
            BlankToNull(instrumentId),
            BlankToNull(path),
            BlankToNull(assignee));
        return Results.Ok(await store.ListAsync(filter, cancellationToken));
    }

    private static async Task<IResult> GetAsync(Guid issueId, IssueStore store, CancellationToken cancellationToken)
    {
        var detail = await store.GetAsync(issueId, cancellationToken);
        return detail is null ? Results.NotFound() : Results.Ok(detail);
    }

    private static async Task<IResult> AssignAsync(
        Guid issueId,
        AssignIssueRequest request,
        HttpContext context,
        IssueStore store,
        CancellationToken cancellationToken) =>
        ToResponse(await store.AssignAsync(issueId, CallerIdentity.Name(context.User), request.Assignee, cancellationToken));

    private static async Task<IResult> DecideAsync(
        Guid issueId,
        DecideIssueRequest request,
        HttpContext context,
        IssueStore store,
        CancellationToken cancellationToken) =>
        ToResponse(await store.DecideAsync(
            issueId,
            new CurationChoice(CallerIdentity.Name(context.User), request.ClaimId, request.Value, request.ValidTo, request.TargetInstrumentId),
            cancellationToken));

    private static async Task<IResult> DismissAsync(
        Guid issueId,
        HttpContext context,
        IssueStore store,
        CancellationToken cancellationToken) =>
        ToResponse(await store.DismissAsync(issueId, CallerIdentity.Name(context.User), cancellationToken));

    private static IResult ToResponse(IssueCommandResult result) =>
        result.IsSuccess ? Results.Ok(result.Detail) : IssueProblems.For(result.Error!);

    private static bool TryParse<TEnum>(string? raw, string name, out TEnum? value, out IssueError? error)
        where TEnum : struct, Enum
    {
        value = null;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
            return true;
        if (Enum.TryParse<TEnum>(raw.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            value = parsed;
            return true;
        }

        error = IssueError.InvalidFilter(name, raw);
        return false;
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
