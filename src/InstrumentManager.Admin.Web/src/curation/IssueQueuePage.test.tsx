import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { issue } from '../test/issues';
import { problem, renderApp, stubApi } from '../test/renderApp';

const queue = [
  issue({ issueId: 'on-time', path: 'fixedIncome.indexPercent' }),
  issue({ issueId: 'late', path: 'issuer.cnpj', status: 'Assigned', assignee: 'curator', slaStage: 'Alert' }),
  issue({ issueId: 'done', path: 'fixedIncome.type', status: 'Resolved' }),
];

test('shows only pending issues by default and links to the detail', async () => {
  stubApi({ 'GET /api/quality/issues': () => queue });
  renderApp('/issues', 'curator');

  expect(await screen.findByRole('link', { name: 'fixedIncome.indexPercent' })).toHaveAttribute('href', '/issues/on-time');
  expect(screen.getByRole('link', { name: 'issuer.cnpj' })).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'fixedIncome.type' })).not.toBeInTheDocument();
  expect(screen.getAllByRole('cell', { name: /^CDB900TESTE1/ })).not.toHaveLength(0);
});

test('sends category and criticality to the API', async () => {
  const calls = stubApi({ 'GET /api/quality/issues': () => queue });
  renderApp('/issues', 'curator');

  await userEvent.selectOptions(await screen.findByLabelText('Categoria'), 'Identity');
  await userEvent.selectOptions(screen.getByLabelText('Criticidade'), 'Critical');

  await waitFor(() =>
    expect(calls.map((call) => call.path)).toContain('/api/quality/issues?category=Identity&criticality=Critical'),
  );
});

test('filters by SLA stage', async () => {
  stubApi({ 'GET /api/quality/issues': () => queue });
  renderApp('/issues', 'curator');

  await userEvent.selectOptions(await screen.findByLabelText('SLA'), 'Alert');
  expect(await screen.findByRole('link', { name: 'issuer.cnpj' })).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'fixedIncome.indexPercent' })).not.toBeInTheDocument();

  await userEvent.selectOptions(screen.getByLabelText('SLA'), 'none');
  expect(await screen.findByRole('link', { name: 'fixedIncome.indexPercent' })).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'issuer.cnpj' })).not.toBeInTheDocument();
});

test('shows the API failure', async () => {
  stubApi({ 'GET /api/quality/issues': () => problem(400, 'Filtro inválido.', 'issue.invalid-filter') });
  renderApp('/issues?category=x', 'curator');

  expect(await screen.findByRole('alert')).toHaveTextContent('Filtro inválido.');
});
