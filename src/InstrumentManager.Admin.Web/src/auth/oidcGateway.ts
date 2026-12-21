import { UserManager, WebStorageStateStore, type User } from 'oidc-client-ts';
import type { AuthConfig } from '../config';
import type { OidcGateway } from './gateway';
import { sessionFromToken } from './session';

export const CallbackPath = '/auth/callback';

/** Cognito por authorization code com PKCE. A API recebe o access token, que traz os grupos do user pool. */
export function createOidcGateway(config: Extract<AuthConfig, { mode: 'oidc' }>): OidcGateway {
  const manager = new UserManager({
    authority: config.authority,
    client_id: config.clientId,
    redirect_uri: window.location.origin + CallbackPath,
    response_type: 'code',
    scope: config.scope,
    automaticSilentRenew: true,
    userStore: new WebStorageStateStore({ store: window.sessionStorage }),
  });
  const toSession = (user: User) => sessionFromToken(user.access_token);
  // O code só pode ser trocado uma vez, e o StrictMode monta a tela de retorno duas.
  let completion: ReturnType<OidcGateway['completeSignIn']> | undefined;

  return {
    mode: 'oidc',
    async restore() {
      const user = await manager.getUser();
      return user && !user.expired ? toSession(user) : null;
    },
    signIn: (returnTo) => manager.signinRedirect({ state: { returnTo } }),
    completeSignIn() {
      completion ??= manager.signinRedirectCallback().then((user) => ({
        session: toSession(user),
        returnTo: (user.state as { returnTo?: string } | undefined)?.returnTo ?? '/',
      }));
      return completion;
    },
    async signOut() {
      await manager.removeUser();
      // O discovery do Cognito não publica end_session_endpoint: o logout é uma URL do domínio do user pool.
      if (!config.logoutEndpoint) return;
      const url = new URL(config.logoutEndpoint);
      url.searchParams.set('client_id', config.clientId);
      url.searchParams.set('logout_uri', window.location.origin + '/');
      window.location.assign(url);
    },
    clear: () => manager.removeUser(),
    onRenewed(listener) {
      const loaded = (user: User) => listener(toSession(user));
      return manager.events.addUserLoaded(loaded);
    },
  };
}
