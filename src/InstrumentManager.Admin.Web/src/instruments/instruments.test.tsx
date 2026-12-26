import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { issue } from '../test/issues';
import { problem, renderApp, stubApi } from '../test/renderApp';
import { displayValue, groupFields } from './fields';
import type { Claim, Instrument, InstrumentSummary, Provenance } from './types';

const Id = '01a2b02d-dbb2-7573-b7f4-b2bc6432767e';
const OtherId = '01a2b02d-db9c-77c1-851d-165632dd55b7';

const summary: InstrumentSummary = {
  instrumentId: Id,
  name: 'ENERGIAS BR ON NM',
  kind: 'Equity',
  status: 'Active',
  version: 2,
  aliases: [
    { idType: 'ISIN', idValue: 'BRENBRACNOR2', sourceSystem: 'inoa' },
    { idType: 'TICKER', idValue: 'ENBR3F', sourceSystem: 'inoa' },
  ],
  issuerCnpj: null,
  issuerName: 'EDP',
  indexer: null,
  maturityDate: null,
};

const instrument: Instrument = {
  instrumentId: Id,
  kind: 'Equity',
  status: 'Active',
  version: 2,
  isPending: false,
  heldFields: ['name'],
  enrichments: {
    analystNote: [
      { sourceId: 'parceiro', itemKey: 'N-1', observedAt: '2026-12-01T10:00:00Z', version: 1, schemaVersion: 1, payload: { rating: 'Buy' } },
    ],
    empty: [],
  },
};

const claim = (overrides: Partial<Claim>): Claim => ({
  claimId: 'claim-new',
  value: 'ENERGIAS BR ON NM',
  sourceId: 'inoa',
  mode: 'Active',
  observedAt: '2026-12-02T10:00:00Z',
  recordedAt: '2026-12-02T10:00:00Z',
  validFrom: null,
  validTo: null,
  confidence: 1,
  revoked: false,
  batchId: 'hash:ENBR3F.json',
  ...overrides,
});

const provenance: Provenance = {
  instrumentId: Id,
  name: 'ENERGIAS BR ON NM',
  segment: 'EquityCash',
  market: 'OddLot',
  security: {
    securityId: 'security-1',
    isin: 'BRENBRACNOR2',
    shareClass: 'ON',
    otherInstruments: [
      { instrumentId: OtherId, name: 'ENERGIAS BR ON', status: 'Active', segment: 'EquityCash', market: 'Cash', tickers: ['ENBR3'] },
    ],
  },
  aliases: [
    { idType: 'TICKER', idValue: 'ENBR3F', sourceSystem: 'inoa', validFrom: null, validTo: null },
    { idType: 'TICKER', idValue: 'OLDT3F', sourceSystem: 'inoa', validFrom: null, validTo: '2026-01-31' },
  ],
  currentLines: [],
  fields: [
    {
      path: 'name',
      history: [
        { value: 'ENERGIAS BR ON NM', winningClaimId: 'claim-new', validFrom: '2026-12-02', validTo: null, recordedAt: '2026-12-02T10:00:00Z' },
        { value: 'EDP BR', winningClaimId: 'claim-old', validFrom: '2026-11-01', validTo: '2026-12-01', recordedAt: '2026-11-01T10:00:00Z' },
      ],
      claims: [
        claim({ claimId: 'claim-shadow', sourceId: 'nelogica', mode: 'Shadow', value: 'ENBR ON' }),
        claim({}),
        claim({ claimId: 'claim-old', value: 'EDP BR' }),
      ],
      claimCount: 40,
    },
  ],
};

const routes = {
  [`GET /api/query/instruments/${Id}`]: () => instrument,
  [`GET /api/master/instruments/${Id}/provenance`]: () => provenance,
};

test('lists the instruments, filters through the API and pages on', async () => {
  const calls = stubApi({
    'GET /api/query/instruments': (call) =>
      call.path.includes('cursor=next')
        ? { items: [{ ...summary, instrumentId: OtherId, aliases: [], name: null }], nextCursor: null }
        : { items: [summary], nextCursor: 'next' },
  });
  renderApp('/instruments', 'reader');

  expect(await screen.findByRole('link', { name: 'ENBR3F' })).toHaveAttribute('href', `/instruments/${Id}`);
  await userEvent.click(screen.getByRole('button', { name: 'Mostrar mais' }));
  expect(await screen.findByRole('link', { name: OtherId })).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Mostrar mais' })).not.toBeInTheDocument();

  await userEvent.selectOptions(screen.getByLabelText('Classe'), 'Equity');
  await userEvent.selectOptions(screen.getByLabelText('Situação'), 'Pending');
  await userEvent.type(screen.getByLabelText('Texto'), ' enbr ');
  await userEvent.click(screen.getByRole('button', { name: 'Buscar' }));
  await screen.findByRole('link', { name: 'ENBR3F' });
  expect(calls.at(-1)?.path).toBe('/api/query/instruments?q=enbr&kind=Equity&status=Pending&limit=50');
});

test('shows the fields with their source, and opens the claims and the previous values', async () => {
  const calls = stubApi(routes);
  renderApp(`/instruments/${Id}`, 'admin');

  const row = (await screen.findByRole('button', { name: 'Origem de name' })).closest('tr')!;
  expect(within(row).getByText('inoa')).toBeInTheDocument();
  expect(within(row).getByText('Retido')).toBeInTheDocument();
  expect(calls.some((call) => call.path === `/api/query/instruments/${Id}?include=*`)).toBe(true);

  await userEvent.click(within(row).getByRole('button'));
  const claims = within(screen.getByRole('table', { name: 'Claims de name' }));
  expect(claims.getByText('Vigente').closest('tr')).toHaveTextContent('ENERGIAS BR ON NM');
  expect(claims.getByText('Shadow').closest('tr')).toHaveTextContent('nelogica');
  expect(claims.getAllByRole('link')[0]).toHaveAttribute('href', '/events?q=hash%3AENBR3F.json');
  expect(within(screen.getByRole('table', { name: 'Valores anteriores de name' })).getByText('01/12/2026')).toBeInTheDocument();
  expect(screen.getByText(/Mostrando 3 de 40 claims/)).toBeInTheDocument();
});

test('shows what is related: the paper, the identifiers and the enrichments', async () => {
  stubApi(routes);
  renderApp(`/instruments/${Id}`, 'reader');

  expect(await screen.findByRole('link', { name: 'ENBR3' })).toHaveAttribute('href', `/instruments/${OtherId}`);
  expect(screen.getByText('inoa · até 31/01/2026')).toBeInTheDocument();
  expect(screen.getByRole('heading', { name: 'analystNote' })).toBeInTheDocument();
  expect(screen.queryByRole('heading', { name: 'empty' })).not.toBeInTheDocument();
  expect(screen.queryByRole('heading', { name: 'Curadoria' })).not.toBeInTheDocument();
  expect(screen.queryByRole('link', { name: /Ver os eventos/ })).not.toBeInTheDocument();
});

test('the curator also sees the issues of the instrument', async () => {
  const calls = stubApi({ ...routes, 'GET /api/quality/issues': () => [issue({ instrumentId: Id })] });
  renderApp(`/instruments/${Id}`, 'curator');

  expect(await screen.findByRole('link', { name: 'fixedIncome.indexPercent' })).toHaveAttribute('href', '/issues/issue-1');
  expect(calls.some((call) => call.path === `/api/quality/issues?instrumentId=${Id}`)).toBe(true);
});

test('keeps the summary when the Master does not answer', async () => {
  stubApi({ ...routes, [`GET /api/master/instruments/${Id}/provenance`]: () => problem(400, 'indisponível') });
  renderApp(`/instruments/${Id}`, 'reader');

  expect(await screen.findByRole('alert')).toHaveTextContent('indisponível');
  expect(screen.getByRole('heading', { name: 'Resumo' })).toBeInTheDocument();
});

test('says when the instrument does not exist', async () => {
  stubApi({});
  renderApp(`/instruments/${Id}`, 'reader');

  expect(await screen.findByRole('alert')).toHaveTextContent('Registro não encontrado.');
});

test('groups the paths by prefix and writes each value for reading', () => {
  const field = (path: string) => ({ path, history: [], claims: [], claimCount: 0 });
  expect(groupFields(['issuer.name', 'new.path', 'name'].map(field)).map(({ label }) => label)).toEqual(['Geral', 'Emissor', 'new']);

  expect(displayValue('2027-01-29')).toBe('29/01/2027');
  expect(displayValue(false)).toBe('Não');
  expect(displayValue(103.5)).toBe('103,5');
  expect(displayValue({ dayCount: 'BusinessDays', base: 252 })).toBe('dayCount: BusinessDays · base: 252');
  expect(displayValue([{ a: 1 }])).toBe('[{"a":1}]');
});
