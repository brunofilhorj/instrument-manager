import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { nelogica, nelogicaItem, proposal, version } from '../test/registry';
import { problem, renderApp, stubApi } from '../test/renderApp';
import type { RegistryVersion, ShadowReport } from './types';

const VersionsUrl = '/api/admin/registry/items/SourceProfile/nelogica/versions';
const emptyReport: ShadowReport = { sourceId: 'nelogica', divergenceCount: 0, coveredPaths: [], divergencesByPath: [] };

/** Registry de uma fonte: a proposta vira rascunho e o envio, pendente. */
function stubSource(report = emptyReport, submit?: () => Response, others: RegistryVersion[] = [], active = version()) {
  let versions: RegistryVersion[] = [active, ...others];
  return stubApi({
    'GET /api/admin/registry/items': () => [nelogicaItem, { ...nelogicaItem, itemId: 'sla', kind: 'CurationSla', key: 'default' }],
    [`GET ${VersionsUrl}`]: () => versions,
    [`POST ${VersionsUrl}`]: () => {
      const draft = proposal({ status: 'Draft' });
      versions = [...versions, draft];
      return draft;
    },
    'POST /api/admin/registry/versions/version-2/submit': () => {
      if (submit) return submit();
      versions = [active, proposal()];
      return proposal();
    },
    'GET /api/quality/shadow/sources/nelogica': () => report,
  });
}

test('lists only sources and opens the profile with targets and mode', async () => {
  stubSource();
  renderApp('/sources', 'admin');

  await userEvent.click(await screen.findByRole('link', { name: 'nelogica' }));

  expect(await screen.findByRole('row', { name: 'Equity, FII Registro inteiro Shadow' })).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'default' })).not.toBeInTheDocument();
});

test('proposes a mode change with a reason and sends it for approval', async () => {
  const calls = stubSource();
  renderApp('/sources/nelogica', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Propor mudança' }));
  const send = screen.getByRole('button', { name: 'Enviar para aprovação' });
  await userEvent.type(screen.getByLabelText('Motivo'), 'Comparada por um mês.');
  expect(send).toBeDisabled();
  await userEvent.selectOptions(screen.getByLabelText('Modo'), 'Active');
  await userEvent.click(send);

  expect(await screen.findByRole('status')).toHaveTextContent('Versão 2 enviada para aprovação');
  expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
    reason: 'Comparada por um mês.',
    effectiveFrom: null,
    content: { ...nelogica, targets: [{ kinds: ['Equity', 'FII'], pathPrefixes: [], mode: 'Active' }] },
  });
  expect(screen.getByText('Aguardando aprovação')).toBeInTheDocument();
  expect(screen.queryByRole('form')).not.toBeInTheDocument();
});

test('schedules the change from the form and refuses a moment in the past', async () => {
  const calls = stubSource();
  renderApp('/sources/nelogica', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Propor mudança' }));
  await userEvent.selectOptions(screen.getByLabelText('Modo'), 'Active');
  await userEvent.type(screen.getByLabelText('Motivo'), 'Ativar em junho.');
  const effective = screen.getByLabelText(/Passa a valer em/);
  await userEvent.type(effective, '2020-01-01T10:00');
  expect(screen.getByText('Escolha um momento no futuro ou deixe a vigência vazia.')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Enviar para aprovação' })).toBeDisabled();

  await userEvent.clear(effective);
  await userEvent.type(effective, '2099-06-30T12:00');
  await userEvent.click(screen.getByRole('button', { name: 'Enviar para aprovação' }));

  await screen.findByRole('status');
  expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({
    effectiveFrom: new Date('2099-06-30T12:00').toISOString(),
  });
});

test('the version history comes before the Shadow report', async () => {
  stubSource();
  renderApp('/sources/nelogica', 'admin');

  const history = await screen.findByRole('region', { name: 'Versões' });
  const report = await screen.findByRole('region', { name: 'Relatório Shadow' });
  expect(history.compareDocumentPosition(report) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
});

test('a new target needs a class, so that none is not read as all', async () => {
  const calls = stubSource();
  renderApp('/sources/nelogica', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Propor mudança' }));
  await userEvent.type(screen.getByLabelText('Motivo'), 'Só o CNPJ.');
  await userEvent.click(screen.getByRole('button', { name: 'Adicionar alvo' }));
  expect(screen.getByRole('button', { name: 'Enviar para aprovação' })).toBeDisabled();

  const added = within(screen.getByRole('group', { name: 'Alvo 2' }));
  await userEvent.click(added.getByRole('checkbox', { name: 'Equity' }));
  await userEvent.type(added.getByLabelText(/Caminhos/), 'issuer.cnpj, name');
  await userEvent.selectOptions(added.getByLabelText('Modo'), 'Active');
  await userEvent.click(screen.getByRole('button', { name: 'Remover alvo 1' }));
  await userEvent.click(screen.getByRole('button', { name: 'Enviar para aprovação' }));

  await screen.findByRole('status');
  expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({
    content: { targets: [{ kinds: ['Equity'], pathPrefixes: ['issuer.cnpj', 'name'], mode: 'Active' }] },
  });
});

test('a proposal keeps the enrichment types of a target', async () => {
  const target = { kinds: [], pathPrefixes: [], mode: 'Active', enrichmentTypes: ['analysis'] };
  const calls = stubSource(emptyReport, undefined, [], version({ content: { ...nelogica, targets: [target] } as never }));
  renderApp('/sources/nelogica', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Propor mudança' }));
  await userEvent.type(screen.getByLabelText('Motivo'), 'Pausar.');
  expect(screen.queryByLabelText(/Caminhos/)).not.toBeInTheDocument();
  await userEvent.selectOptions(screen.getByLabelText('Modo'), 'Off');
  await userEvent.click(screen.getByRole('button', { name: 'Enviar para aprovação' }));

  await screen.findByRole('status');
  expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({
    content: { targets: [{ ...target, mode: 'Off' }] },
  });
});

test('when sending fails, the draft stays in the history to be sent again', async () => {
  stubSource(emptyReport, () => problem(500, 'indisponível'));
  renderApp('/sources/nelogica', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Propor mudança' }));
  await userEvent.type(screen.getByLabelText('Motivo'), 'x');
  await userEvent.selectOptions(screen.getByLabelText('Modo'), 'Off');
  await userEvent.click(screen.getByRole('button', { name: 'Enviar para aprovação' }));

  expect(await screen.findByRole('alert')).toHaveTextContent('A versão 2 ficou em rascunho');
  expect(screen.getByRole('button', { name: 'Enviar versão 2' })).toBeInTheDocument();
});

test('shows Shadow divergences by path and the covered paths', async () => {
  stubSource({
    sourceId: 'nelogica',
    divergenceCount: 1,
    coveredPaths: ['equity.lotSize'],
    divergencesByPath: [
      {
        path: 'equity.lotSize',
        divergenceCount: 1,
        divergences: [
          { instrumentId: 'instrument-1', activeValue: 100, shadowValue: 1, outcome: 'Held', detectedAt: '2026-12-12T15:00:00+00:00' },
        ],
      },
    ],
  });
  renderApp('/sources/nelogica', 'approver');

  const report = within(await screen.findByRole('region', { name: 'Relatório Shadow' }));
  await userEvent.click(await report.findByText('equity.lotSize (1)'));
  expect(report.getByRole('row', { name: /instrument-1 100 1 Held/ })).toBeInTheDocument();
  expect(report.getByText('Caminhos cobertos').nextSibling).toHaveTextContent('equity.lotSize');
  expect(screen.queryByRole('button', { name: 'Propor mudança' })).not.toBeInTheDocument();
});

test('a reader sees the profile without the Shadow report, which the API would refuse', async () => {
  const calls = stubSource();
  renderApp('/sources/nelogica', 'reader');

  expect(await screen.findByRole('heading', { name: 'Perfil vigente (versão 1)' })).toBeInTheDocument();
  expect(screen.queryByRole('region', { name: 'Relatório Shadow' })).not.toBeInTheDocument();
  expect(calls.some((call) => call.path.includes('/shadow/'))).toBe(false);
});

test('warns about pending and scheduled versions before proposing', async () => {
  stubSource(emptyReport, undefined, [
    proposal(),
    proposal({ versionId: 'version-3', version: 3, status: 'Approved', effectiveFrom: '2099-06-30T15:00:00+00:00' }),
  ]);
  renderApp('/sources/nelogica', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Propor mudança' }));

  expect(screen.getByText(/Já há versão aguardando aprovação \(2\)/)).toBeInTheDocument();
  expect(screen.getByText(/A versão 3 já está aprovada e passa a valer em 30\/06\/2099.*a agendada será cancelada/)).toBeInTheDocument();
});
