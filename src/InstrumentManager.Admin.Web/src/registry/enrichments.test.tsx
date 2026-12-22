import { fireEvent, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { nelogicaItem, version } from '../test/registry';
import { problem, renderApp, stubApi, type RecordedCall } from '../test/renderApp';
import type { EnrichmentPolicy, EnrichmentType, RegistryItem, RegistryVersion } from './types';

const note: EnrichmentType = {
  name: 'analystNote',
  version: 1,
  payloadSchema: { type: 'object', required: ['rating'] },
  shape: 'State',
  destination: 'Facet',
  criticality: 'Normal',
  audiences: ['internal'],
};
const noteItem: RegistryItem = { itemId: 'item-note', kind: 'EnrichmentType', key: 'analystNote', activeVersion: 1 };
const typeVersion = version({ kind: 'EnrichmentType', key: 'analystNote', content: note as never });

/** Registry with the items given; what is proposed goes straight to pending. */
function stubRegistry(items: RegistryItem[], versions: Record<string, RegistryVersion[]> = {}) {
  let proposed: RegistryVersion | null = null;
  const propose = (call: RecordedCall) => (proposed = version({ versionId: 'proposed', version: 2, status: 'Draft', ...(call.body as object) }));
  const routes = Object.fromEntries(
    ['SourceProfile/partner', 'EnrichmentType/analystNote', 'EnrichmentPolicy/analystNote'].flatMap((item) => [
      [`GET /api/admin/registry/items/${item}/versions`, () => versions[item] ?? problem(404)],
      [`POST /api/admin/registry/items/${item}/versions`, propose],
    ]),
  );
  return stubApi({
    'GET /api/admin/registry/items': () => items,
    'POST /api/admin/registry/versions/proposed/submit': () => ({ ...proposed!, status: 'PendingApproval' }),
    ...routes,
  });
}

const proposalOf = (calls: RecordedCall[]) => calls.find((call) => call.method === 'POST');
const send = async () => {
  await userEvent.type(screen.getByLabelText('Motivo'), 'Parceiro novo.');
  await userEvent.click(screen.getByRole('button', { name: 'Enviar para aprovação' }));
  expect(await screen.findByRole('status')).toHaveTextContent('enviada para aprovação');
};

test('creates a source that only sends an enrichment type', async () => {
  const calls = stubRegistry([nelogicaItem, noteItem]);
  renderApp('/sources', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Nova fonte' }));
  await userEvent.type(screen.getByLabelText(/Identificador da fonte/), 'NELOGICA');
  expect(screen.getByText('Já existe uma fonte com este identificador.')).toBeInTheDocument();
  await userEvent.clear(screen.getByLabelText(/Identificador da fonte/));
  await userEvent.type(screen.getByLabelText(/Identificador da fonte/), 'partner');
  await userEvent.click(screen.getByRole('button', { name: 'Adicionar alvo' }));
  await userEvent.selectOptions(screen.getByLabelText('Modo'), 'Active');
  await userEvent.selectOptions(screen.getByLabelText('O que libera'), 'enrichment');
  await userEvent.click(screen.getByRole('checkbox', { name: 'Todas as classes' }));
  expect(screen.getByText('Escolha ao menos um tipo em cada alvo de enriquecimento.')).toBeInTheDocument();
  await userEvent.click(screen.getByRole('checkbox', { name: 'analystNote' }));
  await send();

  expect(proposalOf(calls)?.path).toBe('/api/admin/registry/items/SourceProfile/partner/versions');
  expect(proposalOf(calls)?.body).toMatchObject({
    content: {
      sourceId: 'partner',
      canCreateInstruments: false,
      targets: [{ kinds: [], pathPrefixes: [], mode: 'Active', enrichmentTypes: ['analystNote'] }],
    },
  });
});

test('registers a new type and refuses a schema that is not JSON', async () => {
  const calls = stubRegistry([]);
  renderApp('/enrichments', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Novo tipo' }));
  await userEvent.type(screen.getByLabelText(/^Nome/), 'analystNote');
  const schema = screen.getByLabelText(/Schema do conteúdo/);
  fireEvent.change(schema, { target: { value: '{ type: }' } });
  expect(screen.getByText(/JSON inválido/)).toBeInTheDocument();
  fireEvent.change(schema, { target: { value: JSON.stringify(note.payloadSchema) } });
  await send();

  expect(proposalOf(calls)?.path).toBe('/api/admin/registry/items/EnrichmentType/analystNote/versions');
  expect(proposalOf(calls)?.body).toMatchObject({ content: { ...note, previousSchema: null } });
});

test('a new schema becomes the next version and the previous one is still accepted', async () => {
  const calls = stubRegistry([noteItem], { 'EnrichmentType/analystNote': [typeVersion] });
  renderApp('/enrichments/analystNote', 'admin');

  await userEvent.click(await screen.findByRole('button', { name: 'Propor mudança no tipo' }));
  await userEvent.type(screen.getByLabelText('Motivo'), 'x');
  expect(screen.getByRole('button', { name: 'Enviar para aprovação' })).toBeDisabled();
  fireEvent.change(screen.getByLabelText(/Schema do conteúdo/), { target: { value: '{"type":"object"}' } });
  expect(screen.getByRole('checkbox', { name: /aceitando a versão 1/ })).toBeChecked();
  await userEvent.click(screen.getByRole('button', { name: 'Enviar para aprovação' }));

  await screen.findByRole('status');
  expect(proposalOf(calls)?.body).toMatchObject({
    content: {
      version: 2,
      payloadSchema: { type: 'object' },
      previousSchema: { version: 1, payloadSchema: note.payloadSchema },
    },
  });
});

test('proposes the first policy of a type', async () => {
  const calls = stubRegistry([noteItem], { 'EnrichmentType/analystNote': [typeVersion] });
  renderApp('/enrichments/analystNote', 'admin');

  expect(await screen.findByText(/Sem política: tudo passa por aprovação/)).toBeInTheDocument();
  await userEvent.click(screen.getByRole('button', { name: 'Propor política' }));
  await userEvent.click(screen.getByRole('button', { name: 'Adicionar regra' }));
  await userEvent.type(screen.getByLabelText(/^Fontes/), 'partner');
  await userEvent.selectOptions(screen.getByLabelText('Aprovação'), 'Automatic');
  await send();

  const policy: EnrichmentPolicy = {
    type: 'analystNote',
    rules: [{ sources: ['partner'], kinds: [], approval: 'Automatic', closeApproval: 'Automatic' }],
  };
  expect(proposalOf(calls)?.path).toBe('/api/admin/registry/items/EnrichmentPolicy/analystNote/versions');
  expect(proposalOf(calls)?.body).toMatchObject({ content: policy });
});

test('a reader sees the type and the policy in effect without proposing', async () => {
  const policy = { type: 'analystNote', rules: [{ sources: [], kinds: ['Equity'], approval: 'ManualOnException' }] };
  stubRegistry([noteItem], {
    'EnrichmentType/analystNote': [typeVersion],
    'EnrichmentPolicy/analystNote': [version({ kind: 'EnrichmentPolicy', key: 'analystNote', content: policy as never })],
  });
  renderApp('/enrichments/analystNote', 'reader');

  const section = within(await screen.findByRole('region', { name: 'Política de aprovação' }));
  expect(
    section.getByRole('row', { name: 'Todas as fontes Equity Só o suspeito passa por aprovação Automática: aplica o válido' }),
  ).toBeInTheDocument();
  expect(screen.getByRole('region', { name: 'Tipo' })).toHaveTextContent('Um conteúdo atual por chave');
  expect(screen.queryByRole('button', { name: /Propor/ })).not.toBeInTheDocument();
});
