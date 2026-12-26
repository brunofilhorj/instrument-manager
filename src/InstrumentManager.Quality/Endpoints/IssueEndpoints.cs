using InstrumentManager.Auth;
using InstrumentManager.Contracts;
using InstrumentManager.Quality.Issues;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>
/// Fila de curadoria (requisito 7.2): listar com filtro, detalhe, atribuir, decidir e descartar.
/// Só o responsável decide ou descarta; a decisão em lote assume o item que ninguém pegou.
/// A issue nasce do consumidor de <c>im.dq.v1</c>, não desta API.
/// </summary>
public static class IssueEndpoints
{
    /// <summary>Limite de itens numa decisão em lote.</summary>
    public const int MaxSelection = 100;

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
        issues.MapPost("/approvals/decide", DecideApprovalsAsync).WithName("DecideApprovals")
            .Produces<IReadOnlyList<ApprovalResult>>().ProducesProblem(StatusCodes.Status400BadRequest);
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
            new CurationChoice(
                CallerIdentity.Name(context.User),
                request.ClaimId,
                request.Value,
                request.ValidTo,
                request.TargetInstrumentId,
                request.Decision,
                request.EnrichmentItemId,
                request.Reason,
                request.QuarantineId),
            cancellationToken));

    /// <summary>Cada item é decidido na própria transação: o que falhou não desfaz os outros.</summary>
    private static async Task<IResult> DecideApprovalsAsync(
        DecideApprovalsRequest request,
        HttpContext context,
        IssueStore store,
        CancellationToken cancellationToken)
    {
        if (request.Items is not { Count: > 0 })
            return IssueProblems.For(IssueError.MissingField(nameof(request.Items)));
        if (request.Items.Count > MaxSelection)
            return IssueProblems.For(IssueError.InvalidDecision($"Selecione no máximo {MaxSelection} itens."));

        var actor = CallerIdentity.Name(context.User);
        var results = new List<ApprovalResult>(request.Items.Count);
        foreach (var item in request.Items)
        {
            var result = await store.DecideInBatchAsync(
                item.IssueId,
                new CurationChoice(actor, null, null, null, null, request.Decision, item.EnrichmentItemId, request.Reason),
                cancellationToken);
            results.Add(new ApprovalResult(item.IssueId, result.IsSuccess, result.Error?.Code, result.Error?.Message));
        }

        return Results.Ok(results);
    }

    private static async Task<IResult> DismissAsync(
        Guid issueId,
        DismissIssueRequest? request,
        HttpContext context,
        IssueStore store,
        CancellationToken cancellationToken) =>
        ToResponse(await store.DismissAsync(
            issueId, CallerIdentity.Name(context.User), request?.QuarantineId, cancellationToken));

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
