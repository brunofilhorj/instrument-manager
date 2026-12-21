import { useState } from 'react';
import { Navigate, useLocation } from 'react-router-dom';
import { useAuth } from './AuthProvider';

const LocalUsers = ['curator', 'approver', 'admin', 'reader'] as const;

export function LoginPage() {
  const { gateway, session, signedIn } = useAuth();
  const location = useLocation();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const returnTo = (location.state as { returnTo?: string } | null)?.returnTo ?? '/';
  if (session) return <Navigate to={returnTo} replace />;

  const attempt = async (signIn: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await signIn();
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Falha ao entrar.');
      setBusy(false);
    }
  };

  return (
    <main className="login card">
      <div className="login-title">
        <h1>Instrument Manager</h1>
        <p>Curadoria, fontes e aprovações</p>
      </div>
      <div className="login-body">
        {gateway.mode === 'local' ? (
          <>
            <p>Ambiente local. Entre com um dos usuários de teste.</p>
            <div className="login-users">
              {LocalUsers.map((user) => (
                <button
                  key={user}
                  type="button"
                  disabled={busy}
                  onClick={() => attempt(async () => signedIn(await gateway.signIn(user)))}
                >
                  {user}
                </button>
              ))}
            </div>
          </>
        ) : (
          <button
            type="button"
            className="primary"
            disabled={busy}
            onClick={() => attempt(() => gateway.signIn(returnTo))}
          >
            Entrar
          </button>
        )}
        {error && (
          <p role="alert" className="error">
            {error}
          </p>
        )}
      </div>
    </main>
  );
}
