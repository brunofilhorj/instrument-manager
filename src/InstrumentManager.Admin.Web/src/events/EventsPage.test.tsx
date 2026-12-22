import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { renderApp, stubApi } from '../test/renderApp';
import type { EventLogEntry, EventLogPage } from './types';

const approval: EventLogEntry = {
  id: 'registry:0000000000000000012',
  origin: 'registry',
  type: 'registry.approved',
  subject: 'SourceProfile/inoa',
  occurredAt: '2026-12-21T21:10:00Z',
  correlationId: null,
  actor: 'approver',
  payload: { kind: 'SourceProfile', key: 'inoa', version: 3, fromStatus: 'PendingApproval', toStatus: 'Active', reason: 'ok' },
};

const blockedBatch: EventLogEntry = {
  id: '01a29b0f-0000-7000-8000-000000000001',
  origin: 'im.ingest.v1',
  type: 'ingest.batch-normalized',
  subject: 'inoa:hash:CDB900TESTE4.json',
  occurredAt: '2026-12-21T21:11:37Z',
  correlationId: 'hash:CDB900TESTE4.json',
  actor: null,
  payload: {
    sourceId: 'inoa',
    batchId: 'hash:CDB900TESTE4.json',
    format: 'inoa.json',
    candidates: 0,
    profileVersion: 3,
    skipped: [{ reason: 'ScopeOff', kind: 'CDB', count: 1, examples: ['CETIP_CODE:CDB900TESTE4'] }],
  },
};

test('lists registry changes and the batch the source profile blocked, and pages back', async () => {
  const pages: Record<string, EventLogPage> = {
    first: { items: [blockedBatch], nextCursor: 'cursor-1' },
    second: { items: [approval], nextCursor: null },
  };
  const calls = stubApi({
    'GET /api/admin/events': (call) => (call.path.includes('before=cursor-1') ? pages.second : pages.first),
  });
  renderApp('/events', 'admin');

  const events = within(await screen.findByRole('list', { name: 'Eventos' }));
  const batch = events.getByText('Lote de inoa: 0 candidates, 1 item não publicado').closest('li')!;
  expect(within(batch).getByText('1 CDB: fora do escopo (perfil da fonte em Off) (CETIP_CODE:CDB900TESTE4)')).toBeInTheDocument();
  expect(within(batch).getByText('Perfil da fonte na versão 3.')).toBeInTheDocument();
  expect(batch).toHaveClass('attention');

  await userEvent.click(screen.getByRole('button', { name: 'Mais antigos' }));
  const approved = await screen.findByText('SourceProfile/inoa: versão 3 aprovada por approver');
  expect(within(approved.closest('li')!).getByRole('link', { name: 'SourceProfile/inoa' })).toHaveAttribute('href', '/sources/inoa');
  expect(screen.queryByRole('button', { name: 'Mais antigos' })).not.toBeInTheDocument();
  expect(calls.filter((call) => call.path.startsWith('/api/admin/events'))).toHaveLength(2);
});

test('filters by origin and text, and the batch link searches its events', async () => {
  const calls = stubApi({ 'GET /api/admin/events': () => ({ items: [blockedBatch], nextCursor: null }) });
  renderApp('/events', 'admin');

  await userEvent.selectOptions(await screen.findByLabelText('Origem'), 'im.ingest.v1');
  await userEvent.type(screen.getByLabelText('Texto'), 'CDB900');
  await userEvent.click(screen.getByRole('button', { name: 'Buscar' }));
  await screen.findByText(/Lote de inoa/);
  expect(calls.at(-1)?.path).toBe('/api/admin/events?origin=im.ingest.v1&q=CDB900&limit=50');

  await userEvent.click(screen.getByRole('button', { name: 'Lote hash:CDB900TESTE4.json' }));
  expect(await screen.findByLabelText('Texto')).toHaveValue('hash:CDB900TESTE4.json');
  expect(calls.at(-1)?.path).toBe('/api/admin/events?origin=im.ingest.v1&q=hash%3ACDB900TESTE4.json&limit=50');
});

test('only the admin sees the events menu', async () => {
  stubApi({ 'GET /api/admin/registry/items': () => [] });
  renderApp('/sources', 'approver');

  expect(await screen.findByRole('link', { name: 'Aprovações' })).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'Eventos' })).not.toBeInTheDocument();
});
