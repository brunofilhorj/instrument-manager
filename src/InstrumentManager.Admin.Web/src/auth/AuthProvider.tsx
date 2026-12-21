import { useQueryClient } from '@tanstack/react-query';
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import type { AuthGateway } from './gateway';
import type { Session } from './session';

interface AuthState {
  gateway: AuthGateway;
  session: Session | null;
  /** Saiu por vontade própria: o próximo login começa na raiz, porque outro usuário pode não ter a tela atual. */
  leftOnPurpose: boolean;
  /** Token do momento da chamada: a renovação do OIDC troca o token sem refazer os clientes. */
  accessToken(): string | null;
  signedIn(session: Session): void;
  signOut(): Promise<void>;
  /** A API respondeu 401. */
  sessionRejected(): void;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ gateway, children }: { gateway: AuthGateway; children: ReactNode }) {
  const queries = useQueryClient();
  const [session, setSession] = useState<Session | null>(null);
  const [leftOnPurpose, setLeftOnPurpose] = useState(false);
  const [restored, setRestored] = useState(false);
  const token = useRef<string | null>(null);

  const change = useCallback((next: Session | null) => {
    token.current = next?.accessToken ?? null;
    setSession(next);
    if (next) setLeftOnPurpose(false);
  }, []);

  useEffect(() => {
    let active = true;
    gateway
      .restore()
      .catch(() => null)
      .then((existing) => {
        if (!active) return;
        if (existing) change(existing);
        setRestored(true);
      });
    const stop = gateway.onRenewed(change);
    return () => {
      active = false;
      stop();
    };
  }, [gateway, change]);

  const state = useMemo<AuthState>(() => {
    // O cache tem dados de quem saiu; o próximo usuário não pode vê-los.
    const forget = () => {
      change(null);
      queries.clear();
    };
    return {
      gateway,
      session,
      leftOnPurpose,
      accessToken: () => token.current,
      signedIn: change,
      async signOut() {
        setLeftOnPurpose(true);
        forget();
        await gateway.signOut();
      },
      sessionRejected() {
        forget();
        void gateway.clear();
      },
    };
  }, [gateway, session, leftOnPurpose, change, queries]);

  if (!restored) return <p className="page-message">Carregando…</p>;
  return <AuthContext.Provider value={state}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthState {
  const state = useContext(AuthContext);
  if (!state) throw new Error('useAuth fora do AuthProvider.');
  return state;
}

/** Sessão dentro das rotas protegidas por `RequireSession`. */
export function useSession(): Session {
  const { session } = useAuth();
  if (!session) throw new Error('useSession fora de uma rota autenticada.');
  return session;
}
