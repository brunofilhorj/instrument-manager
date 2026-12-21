import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { renderApp, stubApi } from '../test/renderApp';
import type { Notification } from './NotificationCenter';

const notification = (id: string, readAt: string | null = null): Notification => ({
  notificationId: id,
  recipientUser: null,
  recipientRole: 'curator',
  subject: `Aviso ${id}`,
  issueId: 'issue-1',
  createdAt: '2026-12-12T15:00:00+00:00',
  readAt,
});

test('counts the unread ones and updates when one is marked as read', async () => {
  let items = [notification('old', '2026-12-12T16:00:00+00:00'), notification('a'), notification('b')];
  stubApi({
    'GET /api/quality/issues': () => [],
    'GET /api/quality/notifications': () => items,
    'POST /api/quality/notifications/b/read': () => {
      items = items.map((item) => (item.notificationId === 'b' ? notification('b', '2026-12-12T17:00:00+00:00') : item));
      return items[2];
    },
  });
  renderApp('/issues', 'curator');

  await userEvent.click(await screen.findByRole('button', { name: 'Notificações, 2 não lidas' }));
  const list = within(screen.getByRole('region', { name: 'Notificações' }));
  const newest = list.getAllByRole('listitem')[0]!;
  expect(newest).toHaveTextContent('Aviso b');
  expect(within(newest).getByRole('link', { name: 'Abrir issue' })).toHaveAttribute('href', '/issues/issue-1');
  await userEvent.click(within(newest).getByRole('button', { name: 'Marcar como lida' }));

  expect(await screen.findByRole('button', { name: 'Notificações, 1 não lidas' })).toBeInTheDocument();
});

test('an approver sees the notification but not the link to an issue the API would refuse', async () => {
  stubApi({ 'GET /api/quality/notifications': () => [notification('a')] });
  renderApp('/', 'approver');

  await userEvent.click(await screen.findByRole('button', { name: 'Notificações, 1 não lidas' }));

  expect(screen.getByText('Aviso a')).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'Abrir issue' })).not.toBeInTheDocument();
});
