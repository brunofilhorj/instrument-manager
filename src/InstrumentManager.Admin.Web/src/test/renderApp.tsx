import { render } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import { App } from '../App';
import type { LocalGateway } from '../auth/gateway';
import type { Role, Session } from '../auth/session';

export interface RecordedCall {
  method: string;
  path: string;
  authorization: string | null;
  body: unknown;
}

type Handler = (call: RecordedCall) => unknown;

/** Resposta de erro para um handler do `stubApi`. */
export const problem = (status: number, detail?: string, code?: string) =>
  new Response(JSON.stringify({ detail, code }), { status });

/** Troca o `fetch` por respostas por rota (`"GET /api/quality/issues"`, sem a query) e grava as chamadas. */
export function stubApi(routes: Record<string, Handler>) {
  const calls: RecordedCall[] = [];
  const handlers: Record<string, Handler> = { 'GET /api/quality/notifications': () => [], ...routes };
  vi.stubGlobal('fetch', async (input: string, init: RequestInit = {}) => {
    const call: RecordedCall = {
      method: init.method ?? 'GET',
      path: input,
      authorization: new Headers(init.headers).get('Authorization'),
      body: typeof init.body === 'string' ? JSON.parse(init.body) : undefined,
    };
    calls.push(call);
    const handler = handlers[`${call.method} ${input.split('?')[0]}`];
    if (!handler) return problem(404);
    const result = handler(call);
    return result instanceof Response ? result : new Response(JSON.stringify(result), { status: 200 });
  });
  return calls;
}

export function sessionFor(role: Role, ...others: Role[]): Session {
  return {
    accessToken: `token-${role}`,
    subject: role,
    displayName: role,
    roles: [role, ...others],
    expiresAt: Date.now() + 3_600_000,
  };
}

/** A aplicação inteira, já com a sessão do papel (ou sem sessão). O nome do usuário é o do primeiro papel. */
export function renderApp(path: string, role?: Role, ...others: Role[]) {
  const gateway: LocalGateway = {
    mode: 'local',
    restore: async () => (role ? sessionFor(role, ...others) : null),
    signIn: async (user) => sessionFor(user as Role),
    signOut: async () => undefined,
    clear: async () => undefined,
    onRenewed: () => () => undefined,
  };
  return render(
    <MemoryRouter initialEntries={[path]}>
      <App gateway={gateway} />
    </MemoryRouter>,
  );
}
