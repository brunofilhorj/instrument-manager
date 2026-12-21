export type AuthConfig =
  | { mode: 'local' }
  | { mode: 'oidc'; authority: string; clientId: string; scope: string; logoutEndpoint?: string };

export interface AppConfig {
  auth: AuthConfig;
}

/** Configuração lida em tempo de execução: a mesma imagem serve ao compose e aos ambientes com Cognito. */
export async function loadConfig(): Promise<AppConfig> {
  const response = await fetch('/config.json', { cache: 'no-store' });
  if (!response.ok) throw new Error(`config.json respondeu ${response.status}.`);
  return parseConfig(await response.json());
}

export function parseConfig(raw: unknown): AppConfig {
  const auth = (raw as { auth?: Record<string, unknown> } | null)?.auth;
  if (auth?.mode === 'local') return { auth: { mode: 'local' } };
  if (auth?.mode !== 'oidc') throw new Error('config.json: auth.mode precisa ser "local" ou "oidc".');

  const authority = text(auth.authority);
  const clientId = text(auth.clientId);
  if (!authority || !clientId) throw new Error('config.json: o modo oidc exige authority e clientId.');

  return {
    auth: {
      mode: 'oidc',
      authority,
      clientId,
      scope: text(auth.scope) ?? 'openid',
      logoutEndpoint: text(auth.logoutEndpoint),
    },
  };
}

function text(value: unknown): string | undefined {
  return typeof value === 'string' && value.trim() !== '' ? value.trim() : undefined;
}
