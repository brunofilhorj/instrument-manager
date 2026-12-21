namespace InstrumentManager.Quality.Notifications;

/// <summary>Resultado de marcar uma notificação como lida.</summary>
public sealed record NotificationResult(Notification? Notification, NotificationError? Error)
{
    public bool IsSuccess => Error is null && Notification is not null;

    public static NotificationResult Ok(Notification notification) => new(notification, null);

    public static NotificationResult Fail(NotificationError error) => new(null, error);
}
