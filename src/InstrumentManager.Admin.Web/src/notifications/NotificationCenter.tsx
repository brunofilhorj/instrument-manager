import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useApi } from '../api/ApiProvider';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole } from '../auth/session';
import { formatDateTime } from '../format';

export interface Notification {
  notificationId: string;
  recipientUser: string | null;
  recipientRole: string | null;
  subject: string;
  issueId: string | null;
  createdAt: string;
  readAt: string | null;
}

const NotificationsKey = ['notifications'];
const RefreshInterval = 30_000;

/** Central do cabeçalho: não lidas, lista e marcar como lida. O job de SLA do Quality é quem cria as linhas. */
export function NotificationCenter() {
  const { quality } = useApi();
  const queries = useQueryClient();
  const [open, setOpen] = useState(false);
  const { data = [], error } = useQuery({
    queryKey: NotificationsKey,
    queryFn: () => quality.get<Notification[]>('/notifications'),
    refetchInterval: RefreshInterval,
  });
  const markRead = useMutation({
    mutationFn: (id: string) => quality.post<Notification>(`/notifications/${id}/read`),
    onSettled: () => queries.invalidateQueries({ queryKey: NotificationsKey }),
  });
  const unread = data.filter((notification) => !notification.readAt).length;
  const failure = error ?? markRead.error;

  return (
    <div className="notifications" onKeyDown={(event) => event.key === 'Escape' && setOpen(false)}>
      <button
        type="button"
        aria-expanded={open}
        aria-label={`Notificações, ${unread} não lidas`}
        onClick={() => setOpen(!open)}
      >
        Notificações {unread > 0 && <span className="badge count">{unread}</span>}
      </button>
      {open && (
        <div className="notification-panel card" role="region" aria-label="Notificações">
          {failure && <p role="alert" className="error">{failure.message}</p>}
          {data.length === 0 && !failure && <p>Nenhuma notificação.</p>}
          <ul>
            {/* A API devolve da mais antiga para a mais nova. */}
            {data.toReversed().map((notification) => (
              <Item
                key={notification.notificationId}
                notification={notification}
                busy={markRead.isPending}
                onRead={() => markRead.mutate(notification.notificationId)}
                onOpenIssue={() => setOpen(false)}
              />
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}

interface ItemProps {
  notification: Notification;
  busy: boolean;
  onRead(): void;
  onOpenIssue(): void;
}

function Item({ notification, busy, onRead, onOpenIssue }: ItemProps) {
  // O approver também é avisado, mas a API só abre a issue para o curator.
  const canOpenIssue = hasAnyRole(useSession(), ['curator']);
  return (
    <li className={notification.readAt ? 'read' : 'unread'}>
      <span>{notification.subject}</span>
      <small>{formatDateTime(notification.createdAt)}</small>
      <span className="actions">
        {notification.issueId && canOpenIssue && (
          <Link to={`/issues/${notification.issueId}`} onClick={onOpenIssue}>Abrir issue</Link>
        )}
        {!notification.readAt && (
          <button type="button" disabled={busy} onClick={onRead}>Marcar como lida</button>
        )}
      </span>
    </li>
  );
}
