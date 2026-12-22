using InstrumentManager.Admin.Api.EventLog;
using InstrumentManager.Auth;

namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>
/// <c>GET /events</c>: the event log merged with the Registry audit trail, newest first, with cursor paging
/// (decision 25 of the Phase 1 design). Only <c>admin</c> reads it.
/// </summary>
public static class EventEndpoints
{
    public static IEndpointRouteBuilder MapEventEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/events", ListAsync).WithName("ListEvents")
            .RequireAuthorization(AuthPolicies.ReadEvents)
            .Produces<EventLogPage>()
            .ProducesValidationProblem();
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        EventLogStore store,
        string? origin,
        string? type,
        string? q,
        string? before,
        int? limit,
        CancellationToken cancellationToken)
    {
        var cursor = EventLogCursor.TryDecode(before);
        if (!string.IsNullOrWhiteSpace(before) && cursor is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["before"] = ["Cursor inválido."] });
        if (limit is < 1 or > EventLogFilter.MaxLimit)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["limit"] = [$"Use de 1 a {EventLogFilter.MaxLimit}."],
            });

        var filter = new EventLogFilter(origin, type, q, cursor, limit ?? EventLogFilter.DefaultLimit);
        return Results.Ok(await store.ListAsync(filter, cancellationToken));
    }
}
