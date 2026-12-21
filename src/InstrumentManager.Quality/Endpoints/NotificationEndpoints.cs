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
        var notifications = endpoints.MapGroup("/notifications");
        notifications.MapGet("/", ListAsync).WithName("ListNotifications")
            .Produces<IReadOnlyList<Notification>>().ProducesProblem(StatusCodes.Status400BadRequest);
        notifications.MapPost("/{notificationId:guid}/read", MarkReadAsync).WithName("MarkNotificationRead")
            .Produces<Notification>().ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(
        NotificationStore store,
        string? user,
        string[]? role,
        CancellationToken cancellationToken)
    {
        var recipient = string.IsNullOrWhiteSpace(user) ? null : user.Trim();
        var roles = (role ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (recipient is null && roles.Length == 0)
            return NotificationProblems.For(NotificationError.MissingAudience());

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
