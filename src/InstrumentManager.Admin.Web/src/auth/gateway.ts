import type { AuthConfig } from '../config';
import { createLocalGateway } from './localGateway';
import { createOidcGateway } from './oidcGateway';
import type { Session } from './session';

interface GatewayBase {
  /** Sessão ainda válida deste navegador, se houver. */
  restore(): Promise<Session | null>;
  signOut(): Promise<void>;
  /** Esquece a sessão recusada pela API, sem sair do provedor. */
  clear(): Promise<void>;
  /** Avisa quando o provedor renova o token (só no OIDC). */
  onRenewed(listener: (session: Session) => void): () => void;
}

export interface LocalGateway extends GatewayBase {
  mode: 'local';
  signIn(user: string): Promise<Session>;
}

export interface OidcGateway extends GatewayBase {
  mode: 'oidc';
  signIn(returnTo: string): Promise<void>;
  completeSignIn(): Promise<{ session: Session; returnTo: string }>;
}

export type AuthGateway = LocalGateway | OidcGateway;

export function createAuthGateway(config: AuthConfig): AuthGateway {
  return config.mode === 'local' ? createLocalGateway() : createOidcGateway(config);
}
