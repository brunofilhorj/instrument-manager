import { fireEvent, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, test } from 'vitest';
import { detail, issue, Mine, party } from '../test/issues';
import { problem, renderApp, stubApi, type RecordedCall } from '../test/renderApp';
import type { Issue } from './types';

const Url = '/api/quality/issues/issue-1';

/** API de uma issue, já com o curador: cada comando devolve o detalhe com a mudança indicada. */
function stubIssue(overrides: Partial<Issue>, commands: Record<string, (call: RecordedCall) => unknown> = {}) {
  const initial = { ...Mine, ...overrides };
  return stubApi({
    [`GET ${Url}`]: () => detail(initial),
    'GET /api/quality/issues': () => [issue(initial)],
    ...Object.fromEntries(Object.entries(commands).map(([name, handler]) => [`POST ${Url}/${name}`, handler])),
  });
}

const bodyOf = (calls: RecordedCall[], command: string) => calls.find((call) => call.path === `${Url}/${command}`)?.body;

test('choosing a claim with validity sends the decision and shows the result', async () => {
  const calls = stubIssue({}, {
    decide: () =>
      detail({ status: 'Resolved', decision: 'ChooseClaim', decidedBy: 'curator', winningClaimId: 'claim-110', validTo: '2099-06-30' }),
  });
  renderApp('/issues/issue-1', 'curator');

  const decide = await screen.findByRole('button', { name: 'Decidir' });
  expect(decide).toBeDisabled();
  await userEvent.click(screen.getByRole('radio', { name: /110 inoa/ }));
  fireEvent.change(screen.getByLabelText(/Válida até/), { target: { value: '2099-06-30' } });
  await userEvent.click(decide);

  expect(await screen.findByRole('status')).toHaveTextContent('Claim escolhido por curator: 110 (inoa), válida até 30/06/2099');
  expect(bodyOf(calls, 'decide')).toEqual({ claimId: 'claim-110', validTo: '2099-06-30' });
  expect(screen.queryByRole('button', { name: 'Decidir' })).not.toBeInTheDocument();
});

test('an informed value keeps the numeric type of the claims', async () => {
  const calls = stubIssue({}, {
    decide: () => detail({ status: 'Resolved', decision: 'InformValue', decidedBy: 'curator', decisionValue: 110.5 }),
  });
  renderApp('/issues/issue-1', 'curator');

  await userEvent.click(await screen.findByRole('radio', { name: 'Informar outro valor' }));
  await userEvent.type(screen.getByLabelText('Valor'), '1.000,5');
  await userEvent.click(screen.getByRole('button', { name: 'Decidir' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('separador de milhar');
  expect(bodyOf(calls, 'decide')).toBeUndefined();

  await userEvent.clear(screen.getByLabelText('Valor'));
  await userEvent.type(screen.getByLabelText('Valor'), '110,5');
  await userEvent.click(screen.getByRole('button', { name: 'Decidir' }));
  expect(await screen.findByRole('status')).toHaveTextContent('Valor informado por curator: 110.5');
  expect(bodyOf(calls, 'decide')).toEqual({ value: 110.5 });
});

test('a value far from the disputed claims needs an explicit confirmation', async () => {
  const calls = stubIssue({}, {
    decide: () => detail({ status: 'Resolved', decision: 'InformValue', decidedBy: 'curator', decisionValue: 1000.5 }),
  });
  renderApp('/issues/issue-1', 'curator');

  await userEvent.click(await screen.findByRole('radio', { name: 'Informar outro valor' }));
  await userEvent.type(screen.getByLabelText('Valor'), '1000,5');

  expect(screen.getByText(/longe dos claims em disputa \(110 a 112\)/)).toBeInTheDocument();
  const decide = screen.getByRole('button', { name: 'Decidir' });
  expect(decide).toBeDisabled();
  await userEvent.click(screen.getByRole('checkbox', { name: 'Confirmo este valor' }));
  await userEvent.click(decide);

  await screen.findByText(/Valor informado por curator/);
  expect(bodyOf(calls, 'decide')).toEqual({ value: 1000.5 });
});

test('the queue and the detail show the instrument name', async () => {
  stubIssue({});
  renderApp('/issues/issue-1', 'curator');

  expect(await screen.findByText('CDB900TESTE1')).toBeInTheDocument();
});

test('an identity conflict chooses the target instrument, without value or validity', async () => {
  const calls = stubIssue(
    { category: 'Identity', path: 'identity', quarantineId: 'line-1', claims: [{ claimId: 'instrument-a', sourceId: 'inoa', value: 'instrument-a' }] },
    { decide: () => detail({ category: 'Identity', status: 'Resolved', decision: 'AssignInstrument', targetInstrumentId: 'instrument-a' }) },
  );
  renderApp('/issues/issue-1', 'curator');

  await userEvent.click(await screen.findByRole('radio', { name: /instrument-a/ }));
  expect(screen.queryByLabelText(/Válida até/)).not.toBeInTheDocument();
  expect(screen.queryByRole('radio', { name: 'Informar outro valor' })).not.toBeInTheDocument();
  expect(screen.queryByRole('radio', { name: /É outro instrumento/ })).not.toBeInTheDocument();
  await userEvent.click(screen.getByRole('button', { name: 'Decidir' }));

  await screen.findByRole('status');
  expect(bodyOf(calls, 'decide')).toEqual({ targetInstrumentId: 'instrument-a', quarantineId: 'line-1' });
});

test('an identity conflict offers another instrument only when the line can be one', async () => {
  const claims = [{ claimId: 'instrument-a', sourceId: 'inoa', value: 'instrument-a' }];
  const calls = stubIssue(
    { category: 'Identity', path: 'identity', quarantineId: 'line-1', claims, canCreateInstrument: true },
    { decide: () => detail({ category: 'Identity', status: 'Resolved', decision: 'CreateInstrument', decidedBy: 'curator' }) },
  );
  renderApp('/issues/issue-1', 'curator');

  await userEvent.click(await screen.findByRole('radio', { name: /É outro instrumento/ }));
  await userEvent.click(screen.getByRole('button', { name: 'Decidir' }));

  expect(await screen.findByRole('status')).toHaveTextContent('É outro instrumento por curator');
  expect(bodyOf(calls, 'decide')).toEqual({ decision: 'CreateInstrument', quarantineId: 'line-1' });
});

test('a late source can only be dismissed, after confirmation', async () => {
  const calls = stubIssue(
    { category: 'SourceFreshness', path: 'freshness', instrumentId: 'inoa', claims: [] },
    { dismiss: () => detail({ category: 'SourceFreshness', claims: [], status: 'Dismissed', decision: 'Dismiss', decidedBy: 'curator' }) },
  );
  renderApp('/issues/issue-1', 'curator');

  expect(await screen.findByRole('heading', { name: 'Fonte inoa sem atividade' })).toBeInTheDocument();
  expect(screen.getByRole('heading', { name: 'Entenda este alerta' })).toBeInTheDocument();
  expect(screen.getByText(/Outro só abre se a fonte voltar a enviar/)).toBeInTheDocument();
  expect(screen.queryByText('Sem etapa')).not.toBeInTheDocument();
  await userEvent.click(screen.getByRole('button', { name: 'Descartar' }));
  expect(screen.queryByRole('button', { name: 'Decidir' })).not.toBeInTheDocument();
  expect(calls.some((call) => call.method === 'POST')).toBe(false);
  await userEvent.click(screen.getByRole('button', { name: 'Confirmar descarte' }));

  expect(await screen.findByRole('status')).toHaveTextContent('Descartada por curator');
});

test.each([
  [null, 'Atribua a issue a você para decidir.', 'Atribuir a mim'],
  ['ana', 'Esta issue está com ana. Assuma-a para decidir.', 'Assumir a issue'],
])('an issue assigned to %s only shows the dispute until the curator takes it', async (assignee, text, button) => {
  const calls = stubIssue({ assignee, status: assignee ? 'Assigned' : 'Open' }, { assign: () => detail(Mine) });
  renderApp('/issues/issue-1', 'curator');

  expect(await screen.findByText('110')).toBeInTheDocument();
  expect(screen.getByRole('group', { name: 'Responsável' })).toHaveTextContent(text);
  expect(screen.queryByRole('button', { name: 'Decidir' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Descartar' })).not.toBeInTheDocument();
  await userEvent.click(screen.getByRole('button', { name: button }));

  expect(await screen.findByRole('button', { name: 'Decidir' })).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Descartar' })).toBeInTheDocument();
  expect(bodyOf(calls, 'assign')).toEqual({ assignee: 'curator' });
});

test('an identity conflict compares the line received with the instrument and says what choosing it does', async () => {
  const code = (type: string, value: string) => ({ type, value });
  stubIssue({
    category: 'Identity',
    path: 'identity',
    instrumentName: 'PETROBRAS PN',
    claims: [{
      claimId: 'instrument-a',
      sourceId: 'inoa',
      value: party({ currentLineId: '200', identifiers: [code('B3_SECURITY_ID', '300'), code('B3_SECURITY_ID', '200'), code('TICKER', 'PETR4')] }),
    }],
    incoming: party({ name: 'PETR4 TERMO', market: 'EquityForward', identifiers: [code('B3_SECURITY_ID', '999'), code('TICKER', 'PETR4')] }),
  });
  renderApp('/issues/issue-1', 'curator');

  const dispute = within(await screen.findByRole('region', { name: 'O que está em disputa' }));
  expect(dispute.getByRole('row', { name: 'Mercado Cash diferente EquityForward' })).toBeInTheDocument();
  expect(dispute.getByRole('row', { name: 'Ticker PETR4 igual PETR4' })).toBeInTheDocument();
  expect(dispute.getByRole('row', { name: 'securityID (B3) 200 e mais 1 diferente 999' })).toBeInTheDocument();
  expect(screen.getByRole('radio', { name: /É PETROBRAS PN Passa a ter também: securityID \(B3\) 999\./ })).toBeInTheDocument();
  expect(screen.getByRole('heading', { name: 'Conflito de identidade' })).toBeInTheDocument();
});

test.each([
  ['decide', { targetInstrumentId: 'instrument-a' }],
  ['dismiss', {}],
])('when another line replaced the one on screen, %s is refused until the current line is checked', async (command, choice) => {
  const line = (quarantineId: string, securityId: string): Partial<Issue> => ({
    ...Mine,
    category: 'Identity',
    path: 'identity',
    quarantineId,
    claims: [{ claimId: 'instrument-a', sourceId: 'inoa', value: party() }],
    incoming: party({ identifiers: [{ type: 'B3_SECURITY_ID', value: securityId }] }),
  });
  let current = line('line-1', '111');
  const calls = stubApi({
    [`GET ${Url}`]: () => detail(current),
    [`POST ${Url}/${command}`]: () => {
      if (current.quarantineId === 'line-2') return detail({ ...current, status: 'Resolved', decision: 'Dismiss', decidedBy: 'curator' });
      current = line('line-2', '222');
      return problem(409, 'A fonte enviou outra linha.', 'issue.item-replaced');
    },
  });
  const act = async () => {
    if (command === 'decide') {
      await userEvent.click(await screen.findByRole('radio', { name: /PETROBRAS PN/ }));
      await userEvent.click(screen.getByRole('button', { name: 'Decidir' }));
    } else {
      await userEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
      await userEvent.click(screen.getByRole('button', { name: 'Confirmar descarte' }));
    }
  };
  renderApp('/issues/issue-1', 'curator');

  await act();

  expect(await screen.findByRole('row', { name: /222/ })).toBeInTheDocument();
  expect(screen.getByRole('alert')).toHaveTextContent('A fonte enviou outra linha.');
  expect(screen.queryByRole('button', { name: 'Decidir' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Descartar' })).not.toBeInTheDocument();
  await userEvent.click(screen.getByRole('button', { name: 'Conferi a linha atual' }));
  if (command === 'decide') expect(screen.getByRole('radio', { name: /PETROBRAS PN/ })).not.toBeChecked();
  await act();

  expect(await screen.findByText(/Descartada por curator/)).toBeInTheDocument();
  expect(calls.filter((call) => call.method === 'POST').map((call) => call.body)).toEqual([
    { ...choice, quarantineId: 'line-1' },
    { ...choice, quarantineId: 'line-2' },
  ]);
});

test('assigns the issue to the signed-in curator', async () => {
  const calls = stubIssue({ status: 'Open', assignee: null }, { assign: () => detail(Mine) });
  renderApp('/issues/issue-1', 'curator');

  await userEvent.click(await screen.findByRole('button', { name: 'Atribuir a mim' }));

  expect(await screen.findByText('Atribuída')).toBeInTheDocument();
  expect(bodyOf(calls, 'assign')).toEqual({ assignee: 'curator' });
  expect(screen.queryByRole('button', { name: 'Atribuir a mim' })).not.toBeInTheDocument();
});

test('when someone else decided first, shows the reason and the current state', async () => {
  let decided = false;
  stubApi({
    [`GET ${Url}`]: () => detail(decided ? { status: 'Resolved', decision: 'ChooseClaim', decidedBy: 'ana', winningClaimId: 'claim-112' } : Mine),
    [`POST ${Url}/decide`]: () => {
      decided = true;
      return problem(409, 'Transição de Resolved para Resolved não é permitida.', 'issue.invalid-transition');
    },
  });
  renderApp('/issues/issue-1', 'curator');

  await userEvent.click(await screen.findByRole('radio', { name: /110 inoa/ }));
  await userEvent.click(screen.getByRole('button', { name: 'Decidir' }));

  expect(await screen.findByRole('status')).toHaveTextContent('Claim escolhido por ana: 112 (outro)');
  expect(screen.getByRole('alert')).toHaveTextContent('não é permitida');
});

test('a past validity is not accepted', async () => {
  const calls = stubIssue({});
  renderApp('/issues/issue-1', 'curator');

  await userEvent.click(await screen.findByRole('radio', { name: /110 inoa/ }));
  fireEvent.change(screen.getByLabelText(/Válida até/), { target: { value: '2020-01-01' } });
  await userEvent.click(screen.getByRole('button', { name: 'Decidir' }));

  expect(screen.getByLabelText(/Válida até/)).toBeInvalid();
  expect(bodyOf(calls, 'decide')).toBeUndefined();
});
