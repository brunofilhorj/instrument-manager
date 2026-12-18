namespace InstrumentManager.Quality.Notifications;

/// <summary>Grava uma notificação no Quality. Não envia chat nem e-mail.</summary>
public interface INotifier
{
    Task<Guid> NotifyAsync(NotificationDraft draft, CancellationToken cancellationToken);
}
