using InstrumentManager.Auth;
using Microsoft.AspNetCore.Authorization;

namespace InstrumentManager.Master.Provenance;

/// <summary>
/// <c>GET /instruments/{id}/provenance</c>: the audit read of the Admin.Web. The consolidated record stays in the
/// Query API; this only explains it, from the tables the Master owns.
/// </summary>
public static class ProvenanceEndpoints
{
    public static IEndpointRouteBuilder MapProvenanceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/instruments/{instrumentId:guid}/provenance", GetAsync)
            .WithName("GetInstrumentProvenance")
            .RequireAuthorization(AuthPolicies.Read)
            .Produces<InstrumentProvenance>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> GetAsync(
        Guid instrumentId,
        HttpContext context,
        IAuthorizationService authorization,
        ProvenanceStore store,
        CancellationToken cancellationToken)
    {
        // The Shadow report is closed to the reader; its claims are the same data.
        var shadow = await authorization.AuthorizeAsync(context.User, AuthPolicies.ReadShadow);
        var provenance = await store.FindAsync(instrumentId, shadow.Succeeded, cancellationToken);
        return provenance is null ? Results.NotFound() : Results.Ok(provenance);
    }
}
