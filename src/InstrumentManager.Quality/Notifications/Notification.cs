namespace InstrumentManager.Quality.Notifications;

/// <summary>
/// Aviso gravado para um usuário ou para um papel. Quem lê é a pessoa, os papéis dela, ou os dois.
/// O job de SLA (T-24) é quem passa a criar as linhas.
/// </summary>
public sealed record Notification(
    Guid NotificationId,
    string? RecipientUser,
    string? RecipientRole,
    string Subject,
    Guid? IssueId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

/// <summary>Pedido de notificação. Exatamente um destinatário: usuário ou papel.</summary>
public sealed record NotificationDraft(string? RecipientUser, string? RecipientRole, string Subject, Guid? IssueId);

public sealed record NotificationError(string Code, string Message)
{
    public const string NotFoundCode = "notification.not-found";

    public const string MissingAudienceCode = "notification.missing-audience";

    public static NotificationError NotFound(Guid notificationId) =>
        new(NotFoundCode, $"Notificação '{notificationId}' não encontrada.");

    public static NotificationError MissingAudience() =>
        new(MissingAudienceCode, "Informe o usuário, um papel, ou os dois.");
}
