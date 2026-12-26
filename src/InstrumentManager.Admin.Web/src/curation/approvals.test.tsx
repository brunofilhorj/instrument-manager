import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { approval, issue, Mine } from '../test/issues';
import { problem, renderApp, stubApi } from '../test/renderApp';
import type { Issue } from './types';

const Url = '/api/quality/issues/issue-1';
const detailOf = (current: Issue) => ({ issue: current, events: [] });

test('approves the item on the screen after showing what changes', async () => {
  const waiting = approval(Mine, { rating: 'Buy', horizon: 12 }, { rating: 'Hold', horizon: 12 });
  const calls = stubApi({
    [`GET ${Url}`]: () => detailOf(waiting),
    [`POST ${Url}/decide`]: () => detailOf({ ...waiting, status: 'Resolved', decision: 'Approve', decidedBy: 'curator' }),
  });
  renderApp('/issues/issue-1', 'curator');

  const changes = within(await screen.findByRole('region', { name: 'O que muda' }));
  expect(changes.getByRole('row', { name: 'rating Hold Buy' })).toBeInTheDocument();
  expect(changes.queryByRole('row', { name: /horizon/ })).not.toBeInTheDocument();
  expect(screen.getByText('A política pede aprovação.')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Descartar' })).not.toBeInTheDocument();
  await userEvent.click(screen.getByRole('button', { name: 'Aprovar' }));

  expect(await screen.findByRole('status')).toHaveTextContent('Aprovado por curator');
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ decision: 'Approve', enrichmentItemId: 'item-1' });
});

test('declining needs a reason', async () => {
  const waiting = approval(Mine, { rating: 'Buy' });
  const calls = stubApi({
    [`GET ${Url}`]: () => detailOf(waiting),
    [`POST ${Url}/decide`]: () =>
      detailOf({ ...waiting, status: 'Resolved', decision: 'Decline', decidedBy: 'curator', decisionReason: 'Nota antiga.' }),
  });
  renderApp('/issues/issue-1', 'curator');

  const decline = await screen.findByRole('button', { name: 'Recusar' });
  expect(decline).toBeDisabled();
  await userEvent.type(screen.getByLabelText(/Motivo/), ' Nota antiga. ');
  await userEvent.click(decline);

  expect(await screen.findByText('Motivo: Nota antiga.')).toBeInTheDocument();
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
    decision: 'Decline',
    enrichmentItemId: 'item-1',
    reason: 'Nota antiga.',
  });
});

test('when the source sent other content meanwhile, warns, reloads and asks to check it', async () => {
  let current = approval(Mine, { rating: 'Buy' });
  const calls = stubApi({
    [`GET ${Url}`]: () => detailOf(current),
    [`POST ${Url}/decide`]: () => {
      if (current.enrichmentItemId === 'item-2') return detailOf({ ...current, status: 'Resolved', decision: 'Approve', decidedBy: 'curator' });
      current = approval({ ...Mine, enrichmentItemId: 'item-2' }, { rating: 'Sell' });
      return problem(409, 'A fonte enviou outro conteúdo.', 'issue.item-replaced');
    },
  });
  renderApp('/issues/issue-1', 'curator');

  await userEvent.click(await screen.findByRole('button', { name: 'Aprovar' }));

  expect(await screen.findByRole('row', { name: 'rating Sell' })).toBeInTheDocument();
  expect(screen.getByRole('alert')).toHaveTextContent('A fonte enviou outro conteúdo.');
  expect(screen.queryByRole('button', { name: 'Aprovar' })).not.toBeInTheDocument();
  await userEvent.click(screen.getByRole('button', { name: 'Conferi o conteúdo atual' }));
  await userEvent.click(screen.getByRole('button', { name: 'Aprovar' }));

  expect(await screen.findByText(/Aprovado por curator/)).toBeInTheDocument();
  expect(calls.filter((call) => call.method === 'POST').map((call) => call.body)).toEqual([
    { decision: 'Approve', enrichmentItemId: 'item-1' },
    { decision: 'Approve', enrichmentItemId: 'item-2' },
  ]);
});

test('decides the selected items together and tells which ones failed', async () => {
  let queue = [
    approval({ issueId: 'a', instrumentId: 'parceiro:analystNote:A', enrichmentItemId: 'item-a' }, { rating: 'Buy' }),
    approval({ issueId: 'b', instrumentId: 'parceiro:analystNote:B', enrichmentItemId: 'item-b' }, { rating: 'Buy' }, { rating: 'Hold' }),
    issue({ issueId: 'field' }),
  ];
  const calls = stubApi({
    'GET /api/quality/issues': () => queue,
    'POST /api/quality/issues/approvals/decide': () => {
      queue = queue.slice(1);
      return [
        { issueId: 'a', decided: true, code: null, message: null },
        { issueId: 'b', decided: false, code: 'issue.item-replaced', message: 'A fonte enviou outro conteúdo.' },
      ];
    },
  });
  renderApp('/issues', 'curator');

  expect(await screen.findByText('Muda rating · parceiro')).toBeInTheDocument();
  expect(screen.getAllByRole('checkbox')).toHaveLength(3);
  await userEvent.click(screen.getByRole('checkbox', { name: 'Selecionar todos os itens em aprovação' }));
  expect(screen.getByText('2 itens selecionados')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Recusar selecionados' })).toBeDisabled();
  await userEvent.click(screen.getByRole('button', { name: 'Aprovar selecionados' }));

  expect(await screen.findByRole('alert')).toHaveTextContent('parceiro:analystNote:B: A fonte enviou outro conteúdo.');
  expect(screen.getByRole('status')).toHaveTextContent('1 item decidido.');
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
    decision: 'Approve',
    items: [
      { issueId: 'a', enrichmentItemId: 'item-a' },
      { issueId: 'b', enrichmentItemId: 'item-b' },
    ],
  });
  expect(screen.getByRole('checkbox', { name: 'Selecionar parceiro:analystNote:B' })).not.toBeChecked();
});

test('a pending reference shows what was not found and can only be dismissed', async () => {
  stubApi({
    [`GET ${Url}`]: () =>
      detailOf(
        issue({
          ...Mine,
          category: 'PendingReference',
          path: 'reference',
          instrumentId: 'parceiro:analystNote:N-1',
          claims: [{ claimId: 'TICKER:NOVO3', sourceId: 'parceiro', value: 'NOVO3' }],
        }),
      ),
  });
  renderApp('/issues/issue-1', 'curator');

  expect(await screen.findByText('Identificadores não encontrados')).toBeInTheDocument();
  expect(screen.getByText('TICKER:NOVO3')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Decidir' })).not.toBeInTheDocument();
  expect(screen.getByText(/deixa de esperar o instrumento/)).toBeInTheDocument();
});
