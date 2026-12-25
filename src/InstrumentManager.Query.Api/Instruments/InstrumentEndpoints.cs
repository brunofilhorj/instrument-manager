using InstrumentManager.Auth;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;
using Microsoft.Net.Http.Headers;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Listagem resumida com filtros, e consulta completa por <c>instrument_id</c> e por alias, com <c>asOf</c> opcional.
/// <c>include</c> acrescenta os tipos de enriquecimento pedidos, na visão atual.
/// O header <c>Accept</c> escolhe o formato de <c>fields</c>: JSON aninhado (padrão) ou por caminho
/// (<see cref="FieldLayouts.FlatMediaType"/>).
/// </summary>
public static class InstrumentEndpoints
{
    private const string GetByIdRoute = "GetInstrumentById";

    public static IEndpointRouteBuilder MapInstrumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var instruments = endpoints.MapGroup("/instruments").RequireAuthorization(AuthPolicies.Read);
        instruments.MapGet("/", ListAsync)
            .WithName("ListInstruments")
            .Produces<InstrumentListView>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);
        instruments.MapGet("/by-alias", GetByAliasAsync)
            .WithName("GetInstrumentsByAlias")
            .Produces<AliasLookupView>(StatusCodes.Status200OK, FieldLayouts.NestedMediaType, FieldLayouts.FlatMediaType)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status406NotAcceptable);
        instruments.MapGet("/{instrumentId:guid}", GetByIdAsync)
            .WithName(GetByIdRoute)
            .ProducesValidationProblem()
            .Produces<InstrumentView>(StatusCodes.Status200OK, FieldLayouts.NestedMediaType, FieldLayouts.FlatMediaType)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status406NotAcceptable);
        return endpoints;
    }

    // O resumo não tem "fields", então não há formato a negociar: a resposta é sempre application/json.
    private static async Task<IResult> ListAsync(
        [AsParameters] InstrumentListRequest request,
        HttpContext context,
        InstrumentSummaryStore store,
        LinkGenerator links,
        CancellationToken cancellationToken)
    {
        var unknown = InstrumentListRequest.UnknownParameterErrors(context.Request.Query.Keys);
        if (unknown.Count > 0)
            return Results.ValidationProblem(unknown);

        var (filter, errors) = InstrumentListFilter.Parse(request);
        if (filter is null)
            return Results.ValidationProblem(errors);

        var page = await store.ListAsync(filter, cancellationToken);
        return Results.Ok(page with
        {
            Items = page.Items
                .Select(item => item with
                {
                    Href = links.GetPathByName(context, GetByIdRoute, new { instrumentId = item.InstrumentId }),
                })
                .ToList(),
        });
    }

    private static async Task<IResult> GetByIdAsync(
        Guid instrumentId,
        DateOnly? asOf,
        string? include,
        HttpContext context,
        InstrumentReadStore store,
        EnrichmentReadStore enrichments,
        IRegistryCollection<EnrichmentType> types,
        CancellationToken cancellationToken)
    {
        var layout = Negotiate(context);
        if (layout is null)
            return Results.StatusCode(StatusCodes.Status406NotAcceptable);

        var requested = EnrichmentInclude.Parse(include, asOf, AudienceOf(context), types);
        if (requested.Error is not null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(include)] = [requested.Error] });

        var instrument = await store.FindByIdAsync(instrumentId, asOf, cancellationToken);
        if (instrument is null)
            return Results.NotFound();
        if (requested.Types is not null)
            instrument = (await enrichments.AttachAsync([instrument], requested.Types, cancellationToken))[0];

        return Results.Json(instrument.WithLayout(layout.Value), contentType: FieldLayouts.MediaType(layout.Value));
    }

    private static async Task<IResult> GetByAliasAsync(
        string? idType,
        string? idValue,
        DateOnly? asOf,
        string? include,
        HttpContext context,
        InstrumentReadStore store,
        EnrichmentReadStore enrichments,
        IRegistryCollection<EnrichmentType> types,
        CancellationToken cancellationToken)
    {
        var layout = Negotiate(context);
        if (layout is null)
            return Results.StatusCode(StatusCodes.Status406NotAcceptable);

        var type = EnumNames.Parse<IdentifierType>(idType);
        var value = string.IsNullOrWhiteSpace(idValue) ? null : AliasValue.Normalize(idValue);
        var requested = EnrichmentInclude.Parse(include, asOf, AudienceOf(context), types);
        if (type is null || value is null || requested.Error is not null)
            return Results.ValidationProblem(ValidationErrors(type, value, requested.Error));

        var instruments = await store.FindByAliasAsync(type.Value, value, asOf, cancellationToken);
        if (instruments.Count == 0)
            return Results.NotFound();
        if (requested.Types is not null)
            instruments = await enrichments.AttachAsync(instruments, requested.Types, cancellationToken);

        return Results.Json(
            new AliasLookupView(type.Value.ToString(), value, asOf, instruments).WithLayout(layout.Value),
            contentType: FieldLayouts.MediaType(layout.Value));
    }

    private static string? AudienceOf(HttpContext context) => context.User.FindFirst(AuthAudiences.ClaimType)?.Value;

    // A mesma URL responde em dois formatos: Vary avisa a qualquer cache que a chave inclui o Accept.
    private static FieldLayout? Negotiate(HttpContext context)
    {
        context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.Accept);
        return FieldLayouts.Negotiate(context.Request.GetTypedHeaders().Accept);
    }

    private static Dictionary<string, string[]> ValidationErrors(IdentifierType? type, string? value, string? includeError)
    {
        var errors = new Dictionary<string, string[]>();
        if (type is null)
            errors["idType"] = [EnumNames.Hint<IdentifierType>()];
        if (value is null)
            errors["idValue"] = ["Informe o valor do identificador."];
        if (includeError is not null)
            errors["include"] = [includeError];
        return errors;
    }
}
