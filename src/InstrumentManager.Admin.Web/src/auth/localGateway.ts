import type { LocalGateway } from './gateway';
import { isExpired, sessionFromToken } from './session';

const StorageKey = 'im.local.token';

/** Emissor local do compose: usuários fixos, sem senha. O endpoint só existe com as APIs no ambiente Local. */
export function createLocalGateway(): LocalGateway {
  const clear = async () => sessionStorage.removeItem(StorageKey);
  return {
    mode: 'local',
    async restore() {
      const token = sessionStorage.getItem(StorageKey);
      if (!token) return null;
      try {
        const session = sessionFromToken(token);
        if (!isExpired(session)) return session;
      } catch {
        // Token ilegível no armazenamento equivale a não ter sessão.
      }
      await clear();
      return null;
    },
    async signIn(user) {
      const response = await fetch('/api/quality/local/token', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ user }),
      });
      if (!response.ok) throw new Error(`O emissor local respondeu ${response.status}.`);

      const { access_token: token } = (await response.json()) as { access_token: string };
      const session = sessionFromToken(token);
      sessionStorage.setItem(StorageKey, token);
      return session;
    },
    signOut: clear,
    clear,
    onRenewed: () => () => undefined,
  };
}
