using System.Text.Json;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Auth;

namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>
/// API do Registry (requisito 7.1): itens, versões, a Active de cada item, a trilha de auditoria e o fluxo
/// propor → enviar → aprovar ou rejeitar. A ativação acontece na aprovação ou, com vigência futura, pelo job.
/// O item é endereçado por tipo e chave (<c>/registry/items/SourceProfile/{sourceId}</c>); a versão, pelo id.
/// Autenticar é obrigatório: propor exige <c>admin</c>, aprovar exige <c>approver</c>, e o autor vem do token.
/// </summary>
public static class RegistryEndpoints
{
    public static IEndpointRouteBuilder MapRegistryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var registry = endpoints.MapGroup("/registry");
        MapItems(registry.MapGroup("/items"));
        MapVersions(registry.MapGroup("/versions"));
        return endpoints;
    }

    private static void MapItems(RouteGroupBuilder items)
    {
        items.MapGet("/", ListItemsAsync).WithName("ListRegistryItems")
            .RequireAuthorization(AuthPolicies.ReadRegistry)
            .Produces<IReadOnlyList<RegistryItem>>();
        items.MapGet("/{kind}/{key}/versions", ListVersionsAsync).WithName("ListRegistryVersions")
            .RequireAuthorization(AuthPolicies.ReadRegistry)
            .Produces<IReadOnlyList<RegistryVersionResponse>>().ProducesValidationProblem().Produces(StatusCodes.Status404NotFound);
        items.MapGet("/{kind}/{key}/active", GetActiveAsync).WithName("GetActiveRegistryVersion")
            .RequireAuthorization(AuthPolicies.ReadRegistry)
            .Produces<RegistryVersionResponse>().ProducesValidationProblem().Produces(StatusCodes.Status404NotFound);
        items.MapGet("/{kind}/{key}/audit", ListAuditAsync).WithName("ListRegistryAudit")
            .RequireAuthorization(AuthPolicies.ReadRegistry)
            .Produces<IReadOnlyList<RegistryAuditEntry>>().ProducesValidationProblem().Produces(StatusCodes.Status404NotFound);
        items.MapPost("/{kind}/{key}/versions", ProposeAsync).WithName("ProposeRegistryVersion")
            .RequireAuthorization(AuthPolicies.ProposeRegistry)
            .Produces<RegistryVersionResponse>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status400BadRequest);
    }

    private static void MapVersions(RouteGroupBuilder versions)
    {
        versions.MapGet("/{versionId:guid}", GetVersionAsync).WithName("GetRegistryVersion")
            .RequireAuthorization(AuthPolicies.ReadRegistry)
            .Produces<RegistryVersionResponse>().Produces(StatusCodes.Status404NotFound);
        versions.MapPost("/{versionId:guid}/submit", SubmitAsync).WithName("SubmitRegistryVersion")
            .RequireAuthorization(AuthPolicies.ProposeRegistry)
            .Produces<RegistryVersionResponse>().ProducesProblem(StatusCodes.Status409Conflict);
        versions.MapPost("/{versionId:guid}/approve", ApproveAsync).WithName("ApproveRegistryVersion")
            .RequireAuthorization(AuthPolicies.ApproveRegistry)
            .Produces<RegistryVersionResponse>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status409Conflict);
        versions.MapPost("/{versionId:guid}/reject", RejectAsync).WithName("RejectRegistryVersion")
            .RequireAuthorization(AuthPolicies.ApproveRegistry)
            .Produces<RegistryVersionResponse>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> ListItemsAsync(RegistryStore store, CancellationToken cancellationToken) =>
        Results.Ok(await store.ListItemsAsync(cancellationToken));

    private static async Task<IResult> ListVersionsAsync(string kind, string key, RegistryStore store, CancellationToken cancellationToken)
    {
        var (item, problem) = await FindItemAsync(kind, key, store, cancellationToken);
        return item is null
            ? problem
            : Results.Ok((await store.ListVersionsAsync(item.ItemId, cancellationToken)).Select(RegistryVersionResponse.From));
    }

    private static async Task<IResult> GetActiveAsync(string kind, string key, RegistryStore store, CancellationToken cancellationToken)
    {
        if (ParseKind(kind) is not { } itemKind)
            return InvalidKind(kind);

        var active = await store.GetActiveAsync(itemKind, key, cancellationToken);
        return active is null ? Results.NotFound() : Results.Ok(RegistryVersionResponse.From(active));
    }

    private static async Task<IResult> ListAuditAsync(string kind, string key, RegistryStore store, CancellationToken cancellationToken)
    {
        var (item, problem) = await FindItemAsync(kind, key, store, cancellationToken);
        return item is null ? problem : Results.Ok(await store.ListAuditAsync(item.ItemId, cancellationToken));
    }

    private static async Task<IResult> ProposeAsync(
        string kind,
        string key,
        ProposeVersionRequest request,
        HttpContext context,
        RegistryStore store,
        CancellationToken cancellationToken)
    {
        if (ParseKind(kind) is not { } itemKind)
            return InvalidKind(kind);
        if (!HasContent(request))
            return RegistryProblems.For(RegistryError.MissingField(nameof(request.Content)));

        var proposal = new RegistryProposal(
            itemKind, key, request.Content.GetRawText(), CallerIdentity.Name(context.User), request.Reason ?? string.Empty, request.EffectiveFrom);
        var result = await store.ProposeAsync(proposal, cancellationToken);
        return result.IsSuccess
            ? Results.Created($"/registry/versions/{result.Version!.VersionId}", RegistryVersionResponse.From(result.Version))
            : RegistryProblems.For(result.Error!);
    }

    private static async Task<IResult> GetVersionAsync(Guid versionId, RegistryStore store, CancellationToken cancellationToken)
    {
        var version = await store.GetVersionAsync(versionId, cancellationToken);
        return version is null ? Results.NotFound() : Results.Ok(RegistryVersionResponse.From(version));
    }

    private static async Task<IResult> SubmitAsync(
        Guid versionId,
        HttpContext context,
        RegistryStore store,
        CancellationToken cancellationToken) =>
        ToResponse(await store.SubmitAsync(versionId, CallerIdentity.Name(context.User), cancellationToken));

    private static async Task<IResult> ApproveAsync(
        Guid versionId,
        ReviewVersionRequest request,
        HttpContext context,
        RegistryStore store,
        CancellationToken cancellationToken) =>
        ToResponse(await store.ApproveAsync(versionId, CallerIdentity.Name(context.User), request.Reason, cancellationToken));

    private static async Task<IResult> RejectAsync(
        Guid versionId,
        ReviewVersionRequest request,
        HttpContext context,
        RegistryStore store,
        CancellationToken cancellationToken) =>
        ToResponse(await store.RejectAsync(versionId, CallerIdentity.Name(context.User), request.Reason ?? string.Empty, cancellationToken));

    private static IResult ToResponse(RegistryResult result) =>
        result.IsSuccess ? Results.Ok(RegistryVersionResponse.From(result.Version!)) : RegistryProblems.For(result.Error!);

    /// <summary>O item do tipo e da chave, ou a resposta de erro (tipo inválido ou item inexistente).</summary>
    private static async Task<(RegistryItem? Item, IResult Problem)> FindItemAsync(
        string kind,
        string key,
        RegistryStore store,
        CancellationToken cancellationToken)
    {
        if (ParseKind(kind) is not { } itemKind)
            return (null, InvalidKind(kind));

        var item = await store.FindItemAsync(itemKind, key, cancellationToken);
        return (item, Results.NotFound());
    }

    // Só aceita o nome do tipo. Enum.TryParse aceitaria "1" e o trataria como FieldPolicySet.
    private static RegistryItemKind? ParseKind(string kind) =>
        Enum.GetNames<RegistryItemKind>().Contains(kind, StringComparer.Ordinal) ? Enum.Parse<RegistryItemKind>(kind) : null;

    private static IResult InvalidKind(string kind) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["kind"] = [$"Tipo '{kind}' desconhecido. Use {string.Join(", ", Enum.GetNames<RegistryItemKind>())}."],
        });

    private static bool HasContent(ProposeVersionRequest request) =>
        request.Content.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);
}
