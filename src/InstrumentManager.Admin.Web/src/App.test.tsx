import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { nelogicaItem } from './test/registry';
import { problem, renderApp, stubApi } from './test/renderApp';

test('asks for login and returns to the requested page with the token', async () => {
  const calls = stubApi({ 'GET /api/quality/issues': () => [] });
  renderApp('/issues?criticality=Low', undefined);

  await userEvent.click(await screen.findByRole('button', { name: 'curator' }));

  expect(await screen.findByText('Nenhuma issue com estes filtros.')).toBeInTheDocument();
  expect(screen.getByLabelText('Criticidade')).toHaveValue('Low');
  expect(calls.find((call) => call.path.startsWith('/api/quality/issues'))?.authorization).toBe('Bearer token-curator');
});

test('a role without curation does not reach the queue nor call the API', async () => {
  const calls = stubApi({});
  renderApp('/issues', 'reader');

  expect(await screen.findByRole('alert')).toHaveTextContent('Esta tela exige o papel curator.');
  expect(screen.queryByRole('link', { name: 'Curadoria' })).not.toBeInTheDocument();
  expect(calls.some((call) => call.path.startsWith('/api/quality/issues'))).toBe(false);
});

test('goes back to login when the API rejects the token', async () => {
  stubApi({ 'GET /api/quality/issues': () => problem(401) });
  renderApp('/issues', 'curator');

  expect(await screen.findByText(/usuários de teste/)).toBeInTheDocument();
});

test('after signing out the next user starts at the home page', async () => {
  stubApi({ 'GET /api/quality/issues': () => [], 'GET /api/admin/registry/items': () => [] });
  renderApp('/issues', 'curator');

  await userEvent.click(await screen.findByRole('button', { name: 'Sair' }));
  await userEvent.click(await screen.findByRole('button', { name: 'approver' }));

  expect(await screen.findByRole('heading', { name: 'Fontes' })).toBeInTheDocument();
});

test('after signing out the next user does not see what the previous one loaded', async () => {
  let answer: () => unknown = () => [nelogicaItem];
  stubApi({ 'GET /api/admin/registry/items': () => answer() });
  renderApp('/sources', 'admin');
  expect(await screen.findByRole('link', { name: 'nelogica' })).toBeInTheDocument();

  answer = () => problem(500, 'indisponível');
  await userEvent.click(screen.getByRole('button', { name: 'Sair' }));
  await userEvent.click(await screen.findByRole('button', { name: 'approver' }));

  expect(await screen.findByRole('heading', { name: 'Fontes' })).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'nelogica' })).not.toBeInTheDocument();
});
