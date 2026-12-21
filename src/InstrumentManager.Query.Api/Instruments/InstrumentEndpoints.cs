using InstrumentManager.Auth;
using InstrumentManager.Domain;
using Microsoft.Net.Http.Headers;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Consulta pública da Fase 0: por <c>instrument_id</c> e por alias, com <c>asOf</c> opcional.
/// O header <c>Accept</c> escolhe o formato de <c>fields</c>: JSON aninhado (padrão) ou por caminho
/// (<see cref="FieldLayouts.FlatMediaType"/>).
/// </summary>
public static class InstrumentEndpoints
{
    public static IEndpointRouteBuilder MapInstrumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var instruments = endpoints.MapGroup("/instruments").RequireAuthorization(AuthPolicies.Read);
        instruments.MapGet("/by-alias", GetByAliasAsync)
            .WithName("GetInstrumentsByAlias")
            .Produces<AliasLookupView>(StatusCodes.Status200OK, FieldLayouts.NestedMediaType, FieldLayouts.FlatMediaType)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status406NotAcceptable);
        instruments.MapGet("/{instrumentId:guid}", GetByIdAsync)
            .WithName("GetInstrumentById")
            .Produces<InstrumentView>(StatusCodes.Status200OK, FieldLayouts.NestedMediaType, FieldLayouts.FlatMediaType)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status406NotAcceptable);
        return endpoints;
    }

    private static async Task<IResult> GetByIdAsync(
        Guid instrumentId,
        DateOnly? asOf,
        HttpContext context,
        InstrumentReadStore store,
        CancellationToken cancellationToken)
    {
        var layout = Negotiate(context);
        if (layout is null)
            return Results.StatusCode(StatusCodes.Status406NotAcceptable);

        var instrument = await store.FindByIdAsync(instrumentId, asOf, cancellationToken);
        return instrument is null
            ? Results.NotFound()
            : Results.Json(instrument.WithLayout(layout.Value), contentType: FieldLayouts.MediaType(layout.Value));
    }

    private static async Task<IResult> GetByAliasAsync(
        string? idType,
        string? idValue,
        DateOnly? asOf,
        HttpContext context,
        InstrumentReadStore store,
        CancellationToken cancellationToken)
    {
        var layout = Negotiate(context);
        if (layout is null)
            return Results.StatusCode(StatusCodes.Status406NotAcceptable);

        var type = ParseIdType(idType);
        var value = string.IsNullOrWhiteSpace(idValue) ? null : AliasValue.Normalize(idValue);
        if (type is null || value is null)
            return Results.ValidationProblem(ValidationErrors(type, value));

        var instruments = await store.FindByAliasAsync(type.Value, value, asOf, cancellationToken);
        return instruments.Count == 0
            ? Results.NotFound()
            : Results.Json(
                new AliasLookupView(type.Value.ToString(), value, asOf, instruments).WithLayout(layout.Value),
                contentType: FieldLayouts.MediaType(layout.Value));
    }

    // A mesma URL responde em dois formatos: Vary avisa a qualquer cache que a chave inclui o Accept.
    private static FieldLayout? Negotiate(HttpContext context)
    {
        context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.Accept);
        return FieldLayouts.Negotiate(context.Request.GetTypedHeaders().Accept);
    }

    // Só aceita o nome do tipo. Enum.TryParse aceitaria "5" e o trataria como ISIN.
    private static IdentifierType? ParseIdType(string? idType) =>
        Enum.GetValues<IdentifierType>()
            .Select(type => (IdentifierType?)type)
            .FirstOrDefault(type => string.Equals(type.ToString(), idType?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, string[]> ValidationErrors(IdentifierType? type, string? value)
    {
        var errors = new Dictionary<string, string[]>();
        if (type is null)
            errors["idType"] = [$"Use um destes tipos: {string.Join(", ", Enum.GetNames<IdentifierType>())}."];
        if (value is null)
            errors["idValue"] = ["Informe o valor do identificador."];
        return errors;
    }
}
