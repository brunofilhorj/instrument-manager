import { useEffect, useState } from 'react';
import { Link, Navigate, useNavigate } from 'react-router-dom';
import { useAuth } from './AuthProvider';

/** Volta do provedor OIDC com o code. */
export function CallbackPage() {
  const { gateway, signedIn } = useAuth();
  const navigate = useNavigate();
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    if (gateway.mode !== 'oidc') return;
    let active = true;
    gateway.completeSignIn().then(
      ({ session, returnTo }) => {
        if (!active) return;
        signedIn(session);
        navigate(returnTo, { replace: true });
      },
      () => active && setFailed(true),
    );
    return () => {
      active = false;
    };
  }, [gateway, signedIn, navigate]);

  if (gateway.mode !== 'oidc') return <Navigate to="/" replace />;
  if (!failed) return <p className="page-message">Entrando…</p>;
  return (
    <main className="login card">
      <p role="alert" className="error">Não foi possível concluir o login.</p>
      <Link to="/login">Tentar de novo</Link>
    </main>
  );
}
