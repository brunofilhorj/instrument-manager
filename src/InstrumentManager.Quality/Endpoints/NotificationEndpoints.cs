using InstrumentManager.Auth;
using InstrumentManager.Quality.Notifications;

namespace InstrumentManager.Quality.Endpoints;

/// <summary>
/// Central de notificações: as do usuário e as dos papéis dele, e marcar como lida.
/// Quem cria a linha é o job de SLA (T-24), por <see cref="INotifier"/>.
/// </summary>
public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var notifications = endpoints.MapGroup("/notifications").RequireAuthorization(AuthPolicies.Internal);
        notifications.MapGet("/", ListAsync).WithName("ListNotifications")
            .Produces<IReadOnlyList<Notification>>();
        notifications.MapPost("/{notificationId:guid}/read", MarkReadAsync).WithName("MarkNotificationRead")
            .Produces<Notification>().ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        NotificationStore store,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var recipient = CallerIdentity.Name(context.User);
        var roles = CallerIdentity.Roles(context.User);
        return Results.Ok(await store.ListAsync(recipient, roles, cancellationToken));
    }

    private static async Task<IResult> MarkReadAsync(
        Guid notificationId,
        NotificationStore store,
        CancellationToken cancellationToken)
    {
        var result = await store.MarkReadAsync(notificationId, cancellationToken);
        return result.IsSuccess ? Results.Ok(result.Notification) : NotificationProblems.For(result.Error!);
    }
}
