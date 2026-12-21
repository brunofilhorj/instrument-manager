import { expect, test } from 'vitest';
import { parseConfig } from '../config';
import { isExpired, sessionFromToken } from './session';

const token = (claims: object) => {
  const bytes = new TextEncoder().encode(JSON.stringify(claims));
  const payload = btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `header.${payload}.signature`;
};

test('reads the role of the local issuer', () => {
  const session = sessionFromToken(token({ sub: 'curator', role: 'curator', exp: 2_000_000_000 }));

  expect(session).toMatchObject({ subject: 'curator', displayName: 'curator', roles: ['curator'], expiresAt: 2_000_000_000_000 });
});

test('reads the Cognito groups and keeps the sub as the actor', () => {
  const session = sessionFromToken(
    token({ sub: '7f1c-uuid', username: 'joão', 'cognito:groups': ['admin', 'approver'], exp: 2_000_000_000 }),
  );

  expect(session).toMatchObject({ subject: '7f1c-uuid', displayName: 'joão', roles: ['admin', 'approver'] });
});

test('a session ends at the token expiry', () => {
  const session = sessionFromToken(token({ sub: 'a', exp: 1_000 }));

  expect(isExpired(session, 999_999)).toBe(false);
  expect(isExpired(session, 1_000_000)).toBe(true);
});

test('the auth mode has no default', () => {
  expect(() => parseConfig({})).toThrow('auth.mode');
  expect(() => parseConfig({ auth: { mode: 'oidc', authority: 'https://idp.example', clientId: '' } })).toThrow('clientId');
  expect(parseConfig({ auth: { mode: 'local', authority: '' } })).toEqual({ auth: { mode: 'local' } });
});
