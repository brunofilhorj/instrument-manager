export type Role = 'reader' | 'curator' | 'approver' | 'admin';

/** Quem está logado. `subject` é o mesmo nome que as APIs gravam como autor, revisor ou responsável. */
export interface Session {
  accessToken: string;
  subject: string;
  displayName: string;
  roles: readonly string[];
  expiresAt: number;
}

export function hasAnyRole(session: Session, roles: readonly Role[]): boolean {
  return roles.some((role) => session.roles.includes(role));
}

export function isExpired(session: Session, now = Date.now()): boolean {
  return session.expiresAt <= now;
}

/**
 * Lê o access token só para adaptar a tela. Quem valida assinatura e papel é a API.
 * Os papéis vêm em `role` (emissor local) ou `cognito:groups` (Cognito).
 */
export function sessionFromToken(accessToken: string): Session {
  const claims = decodePayload(accessToken);
  const subject = typeof claims.sub === 'string' ? claims.sub : '';
  if (!subject || typeof claims.exp !== 'number') throw new Error('Token sem sub ou exp.');

  const username = claims.username;
  return {
    accessToken,
    subject,
    displayName: typeof username === 'string' && username ? username : subject,
    roles: [...new Set([...list(claims.role), ...list(claims['cognito:groups'])])],
    expiresAt: claims.exp * 1000,
  };
}

function decodePayload(token: string): Record<string, unknown> {
  const payload = token.split('.')[1];
  if (!payload) throw new Error('Token inválido.');
  const binary = atob(payload.replace(/-/g, '+').replace(/_/g, '/'));
  const bytes = Uint8Array.from(binary, (char) => char.charCodeAt(0));
  return JSON.parse(new TextDecoder().decode(bytes)) as Record<string, unknown>;
}

function list(value: unknown): string[] {
  if (typeof value === 'string') return [value];
  return Array.isArray(value) ? value.filter((item): item is string => typeof item === 'string') : [];
}
