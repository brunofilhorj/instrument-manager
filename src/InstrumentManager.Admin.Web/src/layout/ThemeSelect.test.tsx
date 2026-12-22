import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, test } from 'vitest';
import { renderApp, stubApi } from '../test/renderApp';
import { readTheme } from './theme';

afterEach(() => {
  localStorage.clear();
  delete document.documentElement.dataset.theme;
});

test('the header switches the theme and the choice survives a reload', async () => {
  stubApi({ 'GET /api/admin/registry/items': () => [] });
  renderApp('/sources', 'admin');

  const select = await screen.findByLabelText('Tema');
  expect(select).toHaveValue('system');
  await userEvent.selectOptions(select, 'dark');

  expect(document.documentElement.dataset.theme).toBe('dark');
  expect(readTheme()).toBe('dark');

  await userEvent.selectOptions(select, 'system');
  expect(document.documentElement.dataset.theme).toBeUndefined();
  expect(localStorage.getItem('im.theme')).toBeNull();
});
