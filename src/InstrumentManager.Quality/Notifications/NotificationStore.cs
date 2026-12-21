using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Quality.Notifications;

/// <summary>
/// Notificações do Quality. Uma linha por usuário ou por papel; a lista de uma pessoa junta as duas.
/// Marcar como lida é idempotente: a primeira leitura grava <c>read_at</c> e a seguinte não muda.
/// </summary>
public sealed class NotificationStore(NpgsqlDataSource dataSource, TimeProvider clock) : INotifier
{
    public async Task<Guid> NotifyAsync(NotificationDraft draft, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await NotifyAsync(connection, transaction: null, draft, cancellationToken);
    }

    /// <summary>Grava a notificação na transação do job de SLA, junto com a etapa atingida.</summary>
    public async Task<Guid> NotifyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        NotificationDraft draft,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(draft);
        var (user, role, subject) = DraftOf(draft);
        var notificationId = Guid.CreateVersion7();

        await using var command = new NpgsqlCommand(
            """
            INSERT INTO notification (
                notification_id, recipient_user, recipient_role, subject, issue_id, created_at)
            VALUES (
                @notificationId, @recipientUser, @recipientRole, @subject, @issueId, @createdAt)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("notificationId", notificationId);
        command.Parameters.AddWithValue("recipientUser", (object?)user ?? DBNull.Value);
        command.Parameters.AddWithValue("recipientRole", (object?)role ?? DBNull.Value);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("issueId", draft.IssueId is { } issueId ? issueId : DBNull.Value);
        command.Parameters.AddWithValue("createdAt", clock.GetUtcNow());
        await command.ExecuteNonQueryAsync(cancellationToken);
        return notificationId;
    }

    public async Task<IReadOnlyList<Notification>> ListAsync(
        string? user,
        IReadOnlyList<string> roles,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            $"""
            SELECT {Columns}
            FROM notification
            WHERE (@user IS NOT NULL AND recipient_user = @user)
               OR (recipient_role = ANY(@roles))
            ORDER BY created_at, notification_id
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter("user", NpgsqlDbType.Text)
        {
            Value = (object?)BlankToNull(user) ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("roles", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = roles.Count == 0 ? Array.Empty<string>() : roles.ToArray(),
        });

        var notifications = new List<Notification>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            notifications.Add(Read(reader));

        return notifications;
    }

    public async Task<NotificationResult> MarkReadAsync(Guid notificationId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            $"""
            UPDATE notification
            SET read_at = COALESCE(read_at, @readAt)
            WHERE notification_id = @notificationId
            RETURNING {Columns}
            """,
            connection);
        command.Parameters.AddWithValue("notificationId", notificationId);
        command.Parameters.AddWithValue("readAt", clock.GetUtcNow());

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? NotificationResult.Ok(Read(reader))
            : NotificationResult.Fail(NotificationError.NotFound(notificationId));
    }

    private static (string? User, string? Role, string Subject) DraftOf(NotificationDraft draft)
    {
        var user = BlankToNull(draft.RecipientUser);
        var role = BlankToNull(draft.RecipientRole);
        if ((user is null) == (role is null))
            throw new InvalidOperationException("A notificação tem exatamente um destinatário: usuário ou papel.");

        var subject = draft.Subject?.Trim();
        if (string.IsNullOrEmpty(subject))
            throw new InvalidOperationException("'Subject' é obrigatório.");

        return (user, role, subject);
    }

    private const string Columns =
        "notification_id, recipient_user, recipient_role, subject, issue_id, created_at, read_at";

    private static Notification Read(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetGuid(4),
            reader.GetFieldValue<DateTimeOffset>(5),
            reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6));

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
