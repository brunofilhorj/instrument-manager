import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { nelogicaItem, proposal, version } from '../test/registry';
import { problem, renderApp, stubApi, type RecordedCall } from '../test/renderApp';
import type { RegistryVersion } from './types';

const ReviewUrl = '/api/admin/registry/versions/version-2';

/** Uma proposta pendente; cada revisão devolve a versão indicada e a tira da fila. */
function stubPending(proposed: RegistryVersion, reviews: Record<string, (call: RecordedCall) => unknown> = {}) {
  let versions = [version(), proposed];
  return stubApi({
    'GET /api/admin/registry/items': () => [nelogicaItem],
    'GET /api/admin/registry/items/SourceProfile/nelogica/versions': () => versions,
    ...Object.fromEntries(
      Object.entries(reviews).map(([name, handler]) => [
        `POST ${ReviewUrl}/${name}`,
        (call: RecordedCall) => {
          versions = [version()];
          return handler(call);
        },
      ]),
    ),
  });
}

const bodyOf = (calls: RecordedCall[], review: string) => calls.find((call) => call.path === `${ReviewUrl}/${review}`)?.body;

test('compares the proposal with the active version and approves it', async () => {
  const calls = stubPending(proposal(), { approve: () => proposal({ status: 'Active', approver: 'approver' }) });
  renderApp('/approvals', 'approver');

  const card = within(await screen.findByRole('article', { name: 'Perfil de fonte: nelogica, versão 2' }));
  expect(within(card.getByRole('region', { name: 'Vigente' })).getByText('Shadow')).toBeInTheDocument();
  expect(within(card.getByRole('region', { name: 'Proposta' })).getByRole('row', { name: 'Equity issuer.cnpj Active' })).toBeInTheDocument();
  await userEvent.click(card.getByRole('button', { name: 'Aprovar' }));

  expect(await screen.findByRole('status')).toHaveTextContent('Versão 2 de nelogica aprovada e vigente no Registry.');
  expect(bodyOf(calls, 'approve')).toEqual({ reason: null });
  expect(screen.getByText('Nenhuma mudança aguardando aprovação.')).toBeInTheDocument();
});

test('rejecting requires a reason', async () => {
  const calls = stubPending(proposal(), { reject: () => proposal({ status: 'Rejected' }) });
  renderApp('/approvals', 'approver');

  expect(await screen.findByRole('button', { name: 'Rejeitar' })).toBeDisabled();
  await userEvent.type(screen.getByLabelText(/Motivo/), ' Esperar o fechamento. ');
  await userEvent.click(screen.getByRole('button', { name: 'Rejeitar' }));

  expect(await screen.findByRole('status')).toHaveTextContent('rejeitada');
  expect(bodyOf(calls, 'reject')).toEqual({ reason: 'Esperar o fechamento.' });
});

test('the author does not review the own change, even with the approver role', async () => {
  stubPending(proposal({ author: 'Admin ' }));
  renderApp('/approvals', 'admin', 'approver');

  expect(await screen.findByText(/Você propôs esta mudança/)).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Aprovar' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Rejeitar' })).not.toBeInTheDocument();
});

test('without the approver role, someone else\'s change is read only', async () => {
  stubPending(proposal({ author: 'ana' }));
  renderApp('/approvals', 'admin');

  expect(await screen.findByRole('article')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Aprovar' })).not.toBeInTheDocument();
});

test('a profile written in another spelling is shown as JSON', async () => {
  stubPending(proposal({ content: { sourceId: 'nelogica', canCreateInstruments: false, targets: [{ kinds: [], pathPrefixes: [], mode: 'active' }] } }));
  renderApp('/approvals', 'approver');

  expect(within(await screen.findByRole('region', { name: 'Proposta' })).getByText(/"mode": "active"/)).toBeInTheDocument();
});

test('when someone else reviewed first, shows the reason and refreshes the list', async () => {
  stubPending(proposal(), { approve: () => problem(409, 'Transição de Rejected para Approved não é permitida.') });
  renderApp('/approvals', 'approver');

  await userEvent.click(await screen.findByRole('button', { name: 'Aprovar' }));

  expect(await screen.findByText('Nenhuma mudança aguardando aprovação.')).toBeInTheDocument();
  expect(screen.getByRole('alert')).toHaveTextContent('não é permitida');
});

test('the reviewer sees what happens to the scheduled versions', async () => {
  const scheduled = (number: number) =>
    version({ versionId: `version-${number}`, version: number, status: 'Approved', effectiveFrom: '2099-06-30T15:00:00+00:00' });
  stubApi({
    'GET /api/admin/registry/items': () => [nelogicaItem],
    'GET /api/admin/registry/items/SourceProfile/nelogica/versions': () => [version(), scheduled(2), proposal({ versionId: 'version-3', version: 3 }), scheduled(4)],
  });
  renderApp('/approvals', 'approver');

  expect(await screen.findByText(/A versão 2 já está aprovada.*a agendada será cancelada/)).toBeInTheDocument();
  expect(screen.getByText(/A versão 4 já está aprovada.*a substitui quando entrar em vigor/)).toBeInTheDocument();
});
