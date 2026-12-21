using InstrumentManager.Auth;
using InstrumentManager.Quality.Shadow;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>
/// Relatório Shadow por fonte (requisito 5.4): divergências agrupadas por caminho.
/// A divergência não abre issue; o relatório só existe porque o consumidor gravou o evento.
/// </summary>
public static class ShadowReportEndpoints
{
    public static IEndpointRouteBuilder MapShadowReportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/shadow/sources/{sourceId}", ReportAsync).WithName("GetShadowSourceReport")
            .RequireAuthorization(AuthPolicies.ReadShadow)
            .Produces<ShadowSourceReport>();
        return endpoints;
    }

    private static async Task<IResult> ReportAsync(
        string sourceId,
        ShadowReportStore store,
        CancellationToken cancellationToken) =>
        Results.Ok(await store.ReportAsync(sourceId, cancellationToken));
}
