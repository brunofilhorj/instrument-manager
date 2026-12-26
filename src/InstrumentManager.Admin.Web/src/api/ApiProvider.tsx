import { createContext, useContext, useMemo, type ReactNode } from 'react';
import { useAuth } from '../auth/AuthProvider';
import { createHttpClient, type HttpClient } from './http';

/** Um cliente por API. Os caminhos são da mesma origem; o nginx (ou o Vite) encaminha para o host. */
export interface Api {
  quality: HttpClient;
  admin: HttpClient;
  query: HttpClient;
  master: HttpClient;
}

const ApiContext = createContext<Api | null>(null);

export function ApiProvider({ children }: { children: ReactNode }) {
  const { accessToken, sessionRejected } = useAuth();
  const api = useMemo<Api>(() => {
    const client = (baseUrl: string) => createHttpClient({ baseUrl, accessToken, onUnauthorized: sessionRejected });
    return {
      quality: client('/api/quality'),
      admin: client('/api/admin'),
      query: client('/api/query'),
      master: client('/api/master'),
    };
  }, [accessToken, sessionRejected]);
  return <ApiContext.Provider value={api}>{children}</ApiContext.Provider>;
}

export function useApi(): Api {
  const api = useContext(ApiContext);
  if (!api) throw new Error('useApi fora do ApiProvider.');
  return api;
}
